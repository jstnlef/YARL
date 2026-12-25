using Microsoft.AspNetCore.Http.HttpResults;

namespace YARL.Api;

internal static class ApiProblems
{
    public static ValidationProblem Invalid(string field, string code, string? message = null) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message ?? code] },
            extensions: Extensions(code, false));

    public static ProblemHttpResult Error(int status, string code, bool retryable = false) =>
        TypedResults.Problem(statusCode: status, extensions: Extensions(code, retryable));

    public static ProblemHttpResult Error(int status, string code, Dictionary<string, string[]> errors)
    {
        var extensions = Extensions(code, false);
        extensions["errors"] = errors;
        return TypedResults.Problem(statusCode: status, extensions: extensions);
    }

    private static Dictionary<string, object?> Extensions(string code, bool retryable) =>
        new() { ["code"] = code, ["retryable"] = retryable };
}
