using System.Reflection;
using Franz.Common.Mediator.Dispatchers;

namespace Aegis.Infrastructure.Tests.Repositories;

/// <summary>Fails fast if persistence tests unexpectedly dispatch mediator messages.</summary>
public class NoOpDispatcherProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        throw new InvalidOperationException(
            $"Unexpected mediator dispatch during persistence test: {targetMethod?.Name ?? "<unknown>"}.");
    }
}
