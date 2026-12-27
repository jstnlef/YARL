using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using YamlDotNet.Serialization;
using YARL.Accounts;
using YARL.Api;
using YARL.Experiments;
using static YARL.Tests.Api.SubmissionAuthenticationTests;

namespace YARL.Tests.Api;

public sealed partial class ReplayVerificationTests
{
    [Fact]
    public async Task PublicProviderMessagesMatchOpenApi()
    {
        var song = CreateSong();
        string hash = song.Hash.ToString().ToLowerInvariant();
        using var ranked = RankedProvider();
        using var server = ranked.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:Provider:Capabilities:SupportsAccountRegistration", "true");
            builder.UseSetting("Leaderboards:Provider:Capabilities:SupportsLeaderboardRead", "true");
        });
        var contract = new ProviderContract(hash);
        using var client = server.CreateDefaultClient(contract);
        client.BaseAddress = new Uri("https://localhost");

        await client.GetStringAsync("/provider/info", _token);
        var status = await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>($"/songs/{hash}/status", _token);
        var credentials = new { username = "Alice", password = Guid.NewGuid().ToString() };
        (await client.PostAsJsonAsync("/user/register", credentials, _token)).EnsureSuccessStatusCode();
        var login = await client.PostAsJsonAsync("/user/login", credentials, _token);
        var session = (await login.Content.ReadFromJsonAsync<ApiEnvelope<Session>>(_token))!.Data;
        foreach (var count in new[] { 1, 2 })
        {
            var replay = CreateReplay(song, count, false);
            var claims = count == 1 ? JsonSerializer.SerializeToUtf8Bytes(new[]
            {
                new { accountId = session.Account.AccountId, token = session.Token, publishReplay = true }
            }) : Claims(session, null);
            using var request = SubmissionRequest.Create(status!.Data, Guid.NewGuid(), claims, replay,
                _scoringChart, "test", new SongDisplayMetadata(Album: "Café"));
            var receipt = await Receipt(await client.SendAsync(request, _token), "credited");
            var standing = receipt.GetProperty("results")[0].GetProperty("standing");
            if (count == 1)
            {
                // The file path is provider-defined, outside the set of fixed contract routes.
                using var downloads = server.CreateClient();
                using var response = await downloads.GetAsync(standing.GetProperty("replayUrl").GetString(), _token);
                Assert.Equal("application/octet-stream", response.Content.Headers.ContentType!.MediaType);
                Assert.True(response.Headers.CacheControl!.NoStore);
                Assert.Equal(replay, await response.Content.ReadAsByteArrayAsync(_token));
            }
            else
            {
                Assert.False(standing.TryGetProperty("replayUrl", out _));
            }
        }
        string board = $"/leaderboards/song/{hash}";
        await client.GetStringAsync($"{board}/solo?gameMode=FiveFretGuitar&instrument=FiveFretGuitar&difficulty=Expert", _token);
        await client.GetStringAsync($"{board}/band", _token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        await client.GetStringAsync($"/leaderboards/me/summary?songHash={hash}&limit=2", _token);
        (await client.PostAsync("/user/profile", null, _token)).EnsureSuccessStatusCode();
        (await client.PatchAsJsonAsync("/user/update", new { displayName = "Updated" }, _token)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/user/logout", null, _token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/user/profile", null, _token)).StatusCode);
        contract.AssertCoverage();
    }
}

// Validate the actual HTTP messages before client deserialization can hide missing or mistyped fields.
internal sealed class ProviderContract(string songHash) : DelegatingHandler
{
    private readonly JsonNode _document = Load();
    private readonly HashSet<string> _covered = [];

    private static JsonNode Load()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "provider-v1.yaml"));
        var reader = new DeserializerBuilder().WithAttemptingUnquotedStringTypeDeserialization().Build();
        return JsonSerializer.SerializeToNode(reader.Deserialize<object>(yaml))!;
    }

    public void AssertCoverage()
    {
        var operations = _document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject())
            .Select(method => method.Value!["operationId"]!.GetValue<string>());
        Assert.Equal(operations.Order(), _covered.Order());
    }

    private JsonNode Resolve(JsonNode node) =>
        node["$ref"]?.GetValue<string>().Split('/') is ["#", "components", var group, var name]
            ? _document["components"]![group]![name]!
            : node;

    public void ValidateDecision(JsonElement decision) =>
        Validate(_document["components"]!["schemas"]!["Decision"]!, decision, "submission decision");

    private void Validate(JsonNode schema, JsonElement body, string label)
    {
        // OpenAPI 3.1 uses JSON Schema. Keep local references resolvable outside the OpenAPI document.
        var root = new JsonObject
        {
            ["$defs"] = _document["components"]!["schemas"]!.DeepClone(),
            ["allOf"] = new JsonArray(schema.DeepClone())
        };
        var validator = JsonSchema.FromText(root.ToJsonString().Replace("#/components/schemas/", "#/$defs/"),
            new BuildOptions { Dialect = Dialect.Draft202012 });
        var result = validator.Evaluate(body, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });
        if (!result.IsValid)
        {
            // Never print credentials or session tokens from the validated messages.
            var failures = (result.Details ?? []).Where(r => r.Errors is { Count: > 0 })
                .Where(r => !r.EvaluationPath.ToString().EndsWith("/not", StringComparison.Ordinal))
                .SelectMany(r => r.Errors!.Select(error =>
                    $"body{r.InstanceLocation} {(error.Key == "required" ? error.Value : error.Key)}"))
                .Distinct().Take(6);
            Assert.Fail($"{label} violates provider-v1.yaml at {string.Join(", ", failures)}");
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string path = request.RequestUri!.AbsolutePath.Replace(songHash, "{songHash}");
        var operation = _document["paths"]![path]?[request.Method.Method.ToLowerInvariant()];
        Assert.NotNull(operation);
        string name = operation["operationId"]!.GetValue<string>();
        Assert.Equal(operation["security"] == null ? null : "Bearer", request.Headers.Authorization?.Scheme);
        ValidateParameters(request, operation, name);
        if (operation["requestBody"] is { } requestBody)
        {
            var content = request.Content!;
            var media = Resolve(requestBody)["content"]![content.Headers.ContentType!.MediaType!]!;
            var body = content is MultipartFormDataContent form
                ? await ReadForm(form, media["encoding"]!, token)
                : JsonElement.Parse(await content.ReadAsByteArrayAsync(token));
            Validate(media["schema"]!, body, name + " request");
        }

        var response = await base.SendAsync(request, token);
        var responses = operation["responses"]!;
        var declared = Resolve((responses[((int)response.StatusCode).ToString()] ?? responses["default"])!);
        if (declared["content"] is { } types)
        {
            string? type = response.Content.Headers.ContentType?.MediaType;
            Assert.NotNull(type);
            Assert.True(types[type] != null, $"{name} returned an unexpected media type {type}");
            var schema = types[type]!["schema"]!;
            Validate(schema, JsonElement.Parse(await response.Content.ReadAsByteArrayAsync(token)), name + " response");
        }
        else
        {
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(token));
        }
        if (response.IsSuccessStatusCode)
        {
            _covered.Add(name);
        }
        return response;
    }

    private void ValidateParameters(HttpRequestMessage request, JsonNode operation, string name)
    {
        var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
        foreach (var parameter in (operation["parameters"]?.AsArray() ?? []).Select(p => Resolve(p!)))
        {
            string key = parameter["name"]!.GetValue<string>();
            string? value = parameter["in"]!.ToString() switch
            {
                "path" when key == "songHash" => songHash,
                "header" => request.Headers.TryGetValues(key, out var values) ? Assert.Single(values) : null,
                "query" => query.Remove(key, out var values) ? Assert.Single(values) : null,
                _ => throw new NotSupportedException(key)
            };
            if (value == null)
            {
                Assert.False(parameter["required"]?.GetValue<bool>() == true, $"{name} is missing {key}");
                continue;
            }
            var schema = parameter["schema"]!;
            var scalar = schema["type"]?.ToString() == "integer"
                ? JsonElement.Parse(value)
                : JsonSerializer.SerializeToElement(value);
            Validate(schema, scalar, $"{name} {key}");
        }
        Assert.Empty(query);
    }

    private static async Task<JsonElement> ReadForm(MultipartFormDataContent form, JsonNode encoding, CancellationToken token)
    {
        var fields = new JsonObject();
        foreach (var part in form)
        {
            var name = part.Headers.ContentDisposition!.Name!.Trim('"');
            string type = part.Headers.ContentType!.MediaType!;
            Assert.Equal(encoding[name]?["contentType"]?.ToString() ?? "text/plain", type);
            fields.Add(name, type switch
            {
                "application/json" => JsonNode.Parse(await part.ReadAsByteArrayAsync(token)),
                // Binary string length in the schema counts bytes.
                "application/octet-stream" => Encoding.Latin1.GetString(await part.ReadAsByteArrayAsync(token)),
                _ => await part.ReadAsStringAsync(token)
            });
        }
        return JsonSerializer.SerializeToElement(fields);
    }
}
