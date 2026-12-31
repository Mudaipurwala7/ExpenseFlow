using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;

namespace ExpenseFlow.Application.Idempotency;

/// <summary>
/// Runs an operation at most once per idempotency key. The operation's writes and the stored
/// response commit in one transaction, so neither can exist without the other.
/// </summary>
public sealed class IdempotencyExecutor(IIdempotencyStore store, IUnitOfWork unitOfWork)
{
    private static readonly Error InProgressError = Error.Conflict(
        "idempotency_in_progress",
        "A request with this Idempotency-Key is still being processed. Try again shortly.");

    private static readonly Error PayloadMismatchError = Error.Unprocessable(
        "idempotency_key_payload_mismatch",
        "This Idempotency-Key was already used with a different request body.");

    public async Task<Result<IdempotentResponse>> ExecuteAsync(
        IdempotencyScope scope,
        string requestHash,
        Func<CancellationToken, Task<StoredResponse>> operation,
        CancellationToken cancellationToken)
    {
        // Chosen here, not in the store, so the finally block can release the record even when
        // the request is aborted while the insert is on its way.
        var recordId = Guid.CreateVersion7();
        var mustRelease = true;

        try
        {
            var slot = await store.AcquireAsync(recordId, scope, requestHash, cancellationToken);
            switch (slot)
            {
                case IdempotencySlot.InProgress:
                    mustRelease = false;
                    return InProgressError;

                case IdempotencySlot.Completed earlier:
                    mustRelease = false;
                    return earlier.RequestHash == requestHash
                        ? new IdempotentResponse(earlier.Response, IsReplay: true)
                        : PayloadMismatchError;
            }

            var response = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var produced = await operation(ct);

                // Rolls the operation back when another request has taken over the key.
                if (!await store.CompleteAsync(recordId, produced, ct)) throw new LeaseLostException();
                return produced;
            }, cancellationToken);

            mustRelease = false;
            return new IdempotentResponse(response, IsReplay: false);
        }
        catch (LeaseLostException)
        {
            return InProgressError;
        }
        finally
        {
            if (mustRelease) await store.ReleaseAsync(recordId);
        }
    }

    private sealed class LeaseLostException : Exception;
}
