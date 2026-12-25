using System;
using System.Threading;

namespace Aegis.SDK.Services;

/// <summary>
/// Serializes policy snapshot creation with publication of a batch of policy files.
/// The critical section must remain limited to configuration reload/binding or file publication.
/// </summary>
public sealed class PolicyConfigurationGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>
    /// Enters the synchronous policy configuration critical section.
    /// This is intentionally synchronous because Microsoft DI service factories are synchronous.
    /// </summary>
    public IDisposable Enter()
    {
        _semaphore.Wait();
        return new Releaser(_semaphore);
    }

    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim? _semaphore;

        public Releaser(SemaphoreSlim semaphore)
        {
            _semaphore = semaphore;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _semaphore, null)?.Release();
        }
    }
}
