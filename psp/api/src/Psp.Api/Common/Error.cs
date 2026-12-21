namespace Psp.Api.Common;

public enum ErrorType
{
    Validation,
    Unauthorized,
    NotFound,
    Conflict,
    Unavailable,

    /// <summary>A valid request that the business rules refuse (422), e.g. a suspended merchant.</summary>
    Rejected,
}

/// <summary>An expected failure, e.g. an email that is already taken. Unexpected failures are exceptions.</summary>
/// <param name="Code">Stable identifier for the client, e.g. "email_taken".</param>
/// <param name="Message">Text that can be shown to the user.</param>
public sealed record Error(ErrorType Type, string Code, string Message)
{
    public IResult ToHttpResult() => Results.Problem(
        title: Message,
        statusCode: Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
            ErrorType.Rejected => StatusCodes.Status422UnprocessableEntity,
            _ => throw new InvalidOperationException($"Unknown error type {Type}."),
        },
        extensions: new Dictionary<string, object?> { ["code"] = Code });
}
