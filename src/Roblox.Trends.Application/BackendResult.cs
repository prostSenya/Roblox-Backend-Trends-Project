namespace Roblox.Trends.Application;

public sealed class BackendResult<T> where T : class
{
	private BackendResult(BackendResultKind kind, T? value, string? errorCode)
	{
		Kind = kind;
		Value = value;
		ErrorCode = errorCode;
	}

	public BackendResultKind Kind { get; }
	public T? Value { get; }
	public string? ErrorCode { get; }

	public static BackendResult<T> Success(T value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return new BackendResult<T>(BackendResultKind.Success, value, null);
	}

	public static BackendResult<T> NotFound() => new(BackendResultKind.NotFound, null, "not_found");
	public static BackendResult<T> Invalid(string errorCode) => new(BackendResultKind.Invalid, null, errorCode);
	public static BackendResult<T> Conflict(string errorCode) => new(BackendResultKind.Conflict, null, errorCode);

	public static BackendResult<T> Unavailable(string errorCode)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
		return new BackendResult<T>(BackendResultKind.Unavailable, null, errorCode);
	}
}
