namespace TruckMate.Application.Common;

public enum ResultState
{
    Success,
    SuccessWithWarnings,
    Failure
}

public class Result
{
    public bool IsSuccess { get; }
    public string? Error { get; }
    public IReadOnlyList<string> Warnings { get; }
    public ResultState State => !IsSuccess
        ? ResultState.Failure
        : Warnings.Count > 0
            ? ResultState.SuccessWithWarnings
            : ResultState.Success;

    protected Result(bool isSuccess, string? error, IReadOnlyList<string>? warnings = null)
    {
        IsSuccess = isSuccess;
        Error = error;
        Warnings = warnings ?? Array.Empty<string>();
    }

    public static Result Success() => new(true, null);

    public static Result Success(params string[] warnings) => new(true, null, warnings);

    public static Result Failure(string error) => new(false, error);
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    private Result(bool isSuccess, T? value, string? error, IReadOnlyList<string>? warnings = null)
        : base(isSuccess, error, warnings)
    {
        Value = value;
    }

    public static Result<T> Success(T value) => new(true, value, null);

    public static Result<T> Success(T value, IReadOnlyList<string> warnings) => new(true, value, null, warnings);

    public new static Result<T> Failure(string error) => new(false, default, error);
}
