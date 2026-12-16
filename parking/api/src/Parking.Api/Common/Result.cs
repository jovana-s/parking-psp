namespace Parking.Api.Common;

/// <summary>Outcome of a handler: either a value or an expected error.</summary>
public sealed class Result<T>
{
    private readonly T? _value;

    private Result(T? value, Error? error)
    {
        _value = value;
        Error = error;
    }

    public Error? Error { get; }

    public bool IsSuccess => Error is null;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"A failed result has no value ({Error!.Code}).");

    /// <summary>Converts a success with the given function, and an error to a problem response.</summary>
    public IResult ToHttpResult(Func<T, IResult> onSuccess) =>
        IsSuccess ? onSuccess(Value) : Error!.ToHttpResult();

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(Error error) => new(default, error);
}
