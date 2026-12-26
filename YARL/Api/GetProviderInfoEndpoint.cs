using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using YARL.Provider;
using YARL.Verification;

namespace YARL.Api;

internal static class GetProviderInfoEndpoint
{
    public static RouteHandlerBuilder Map(RouteGroupBuilder group) =>
        group.MapGet("/info", Handle)
            .WithName("GetProviderInfo");

    private static Ok<ApiEnvelope<ProviderInfoResponse>> Handle(
        IOptions<ProviderMetadataOptions> options, ValidatorVersion validator)
    {
        var response = new ProviderInfoResponse(
            options.Value.DisplayName,
            options.Value.ProviderType,
            options.Value.ApiVersion,
            options.Value.Capabilities,
            validator.ReplayVersion,
            validator.EngineVersion,
            [ProviderInfoResponse.PilotPreset]);

        return TypedResults.Ok(ApiEnvelope<ProviderInfoResponse>.Ok(response));
    }
}
