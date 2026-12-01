using Essenthos.Core.Pages;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>
/// A waiter whose own request is cancelled stops with it: it does not wait out a making whose
/// result nobody will read, and it does not start another. The next caller with a live request
/// composes the page again — a cancelled waiter leaves nothing behind.
/// </summary>
public sealed class PageCacheTests : IDisposable
{
    private readonly PageCache _cache = new();

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task AWaiterWhoseRequestIsCancelledStopsInsteadOfMakingItAgain()
    {
        using var waiterToken = new CancellationTokenSource();
        var composed = 0;
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var maker = _cache.Remember("page:/people/moses", PageCache.Page, async () =>
        {
            Interlocked.Increment(ref composed);
            return await gate.Task;
        });
        var waiter = _cache.Remember("page:/people/moses", PageCache.Page, () => Task.FromResult("<html>"),
            cancellationToken: waiterToken.Token);
        waiterToken.Cancel();
        gate.SetCanceled();

        await FluentActions.Awaiting(() => waiter).Should().ThrowAsync<OperationCanceledException>();
        composed.Should().Be(1, "the waiter stopped with its request instead of making the page again");

        await FluentActions.Awaiting(() => maker).Should().ThrowAsync<OperationCanceledException>(
            "the making itself failed, taking the waiters with it");

        (await _cache.Remember("page:/people/moses", PageCache.Page, () =>
        {
            Interlocked.Increment(ref composed);
            return Task.FromResult("<html>");
        })).Should().Be("<html>");
        composed.Should().Be(2, "the next caller with a live request composes it again");
    }
}
