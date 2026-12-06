namespace FinQueryAgent.Domain.Enums;

public enum TransactionType
{
    Income = 1,
    Expense = 2
}

public enum TransactionSource
{
    Text = 1,
    ReceiptImage = 2,
    VoiceNote = 3
}

public enum PendingStatus
{
    Pending = 1,
    Confirmed = 2,
    Cancelled = 3,
    Expired = 4
}

public enum QueryLogStatus
{
    Success = 1,
    ValidationRejected = 2,
    ExecutionFailed = 3,
    RetryExhausted = 4
}