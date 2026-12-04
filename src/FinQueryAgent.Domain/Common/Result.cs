namespace FinQueryAgent.Domain.Common;

public class Result
{
    protected Result(bool isSuccess, string? error)
    {
        if (isSuccess && !string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException("Başarılı bir sonuç hata mesajı içeremez.");
        }

        if (!isSuccess && string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException("Başarısız bir sonuç mutlaka bir hata mesajı içermelidir.");
        }

        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public string? Error { get; }

    public static Result Success() => new(true, null);
    public static Result Failure(string error) => new(false, error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value) : base(true, null)
    {
        _value = value;
    }

    private Result(string error) : base(false, error)
    {
        _value = default;
    }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException(
            $"Başarısız bir sonucun Value özelliğine erişilemez. Hata: {Error}");

    public static Result<T> Success(T value) => new(value);
    public new static Result<T> Failure(string error) => new(error);
}