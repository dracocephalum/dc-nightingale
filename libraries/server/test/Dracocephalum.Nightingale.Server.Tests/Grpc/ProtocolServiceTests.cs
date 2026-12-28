using System.Reflection;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Grpc;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Grpc;

/// <summary>
/// The rule that a protocol's service is a translator: it is made from the managers that hold
/// the rules, and the call's context, and from nothing below them, a store, a tail, a router
/// or the host's settings. A service that takes one of those has a rule in it that a second
/// protocol would have to repeat.
/// </summary>
public sealed class ProtocolServiceTests
{
    /// <summary>The services not yet made so, each with an entry in <c>TODO.md</c>.</summary>
    private static readonly string[] NotYetTranslators = [nameof(ServerFeaturesService)];

    [Fact]
    public void EveryService_ShouldTakeOnlyManagersAndTheCallsContext()
    {
        // Act
        var offenders = Services()
            .Where(service => !NotYetTranslators.Contains(service.Name))
            .SelectMany(service => TakenBelowTheManagers(service).Select(taken => $"{service.Name} takes {taken.Name}"))
            .ToList();

        // Assert
        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void EveryServiceListedAsNotYetATranslator_ShouldStillTakeSomethingBelowTheManagers()
    {
        // Act: a service that was made a translator and is still listed hides the next one that is not.
        var done = Services()
            .Where(service => NotYetTranslators.Contains(service.Name) && !TakenBelowTheManagers(service).Any())
            .Select(service => service.Name)
            .ToList();

        // Assert
        done.ShouldBeEmpty();
        NotYetTranslators.ShouldBeSubsetOf(Services().Select(service => service.Name));
    }

    private static IEnumerable<Type> Services() =>
        typeof(StreamsService).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(StreamsService).Namespace && type.IsClass && !type.IsAbstract && type.Name.EndsWith("Service", StringComparison.Ordinal));

    private static IEnumerable<Type> TakenBelowTheManagers(Type service) =>
        service.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .Where(taken => taken != typeof(CallContext) && !taken.Name.EndsWith("Manager", StringComparison.Ordinal));
}
