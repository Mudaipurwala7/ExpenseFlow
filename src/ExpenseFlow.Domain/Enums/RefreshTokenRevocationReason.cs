namespace ExpenseFlow.Domain.Enums;

/// <summary>Why a refresh token stopped being usable before it expired.</summary>
public enum RefreshTokenRevocationReason
{
    Rotated = 0,
    ReuseDetected = 1,
    LoggedOut = 2,
}
