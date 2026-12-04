
namespace EvenUp.Api.Services;

public enum ExpenseError
{
    None,
    GroupNotFound,
    ExpenseNotFound,
    InvalidRequest,
    ShareSumMismatch,
    Forbidden,
    // The request acts as a signed-in member but carries no valid sign-in.
    Unauthenticated,
}

public class ExpenseResult<T>
{
    public bool Succeeded { get; private init; }
    public T? Value { get; private init; }
    public ExpenseError Error { get; private init; }

    public static ExpenseResult<T> Ok(T value) => new() { Succeeded = true, Value = value, Error = ExpenseError.None };
    public static ExpenseResult<T> Fail(ExpenseError error) => new() { Succeeded = false, Error = error };
}
