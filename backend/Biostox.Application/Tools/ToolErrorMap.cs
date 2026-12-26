using Biostox.Application.Common;
using FluentValidation;

namespace Biostox.Application.Tools;

/// <summary>
/// The exceptions of the API's commands and queries as tool refusals, following how the API answers them. What the caller
/// may not see or do is <c>not-found</c>; anything the API answers 500 says nothing more than <c>internal</c>.
/// </summary>
public static class ToolErrorMap
{
    public static ToolException From(Exception exception) => exception switch
    {
        ToolException tool => tool,
        ValidationException invalid => new ToolException(ToolErrors.InvalidInput,
            invalid.Errors.FirstOrDefault()?.ErrorMessage ?? "The input isn't valid."),
        ProblemException problem => FromProblem(problem),
        ArgumentException argument => new ToolException(ToolErrors.InvalidInput, argument.Message),
        _ => new ToolException(ToolErrors.Internal, "Something went wrong on the server.")
    };

    private static ToolException FromProblem(ProblemException problem)
    {
        var code = problem.Code switch
        {
            "feature-not-included" or "product-not-included" => ToolErrors.FeatureNotIncluded,
            "limit-reached" or "follow-limit" or "view-limit" or "usage-limit" => ToolErrors.LimitReached,
            _ => problem.Status switch
            {
                403 or 404 => ToolErrors.NotFound,
                402 => ToolErrors.LimitReached,
                429 => ToolErrors.RateLimited,
                400 or 409 or 413 or 422 => ToolErrors.InvalidInput,
                _ => ToolErrors.Internal
            }
        };
        // A server-side problem's detail can say what failed upstream; a refusal's is meant for the caller.
        var message = code == ToolErrors.Internal ? "Something went wrong on the server; try again later." : problem.Message;
        return new ToolException(code, message);
    }
}
