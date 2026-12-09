using System.Reflection;
using NetArchTest.Rules;

namespace Liveforge.ArchitectureTests;

/// <summary>
/// Enforces the dependency rule: dependencies point inwards (Api -> Infrastructure -> Application -> Domain).
/// If one of these fails, a layer is leaking into another one.
/// </summary>
public sealed class LayerDependencyTests
{
    private static readonly Assembly DomainAssembly = typeof(Domain.AssemblyMarker).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(Application.DependencyInjection).Assembly;

    [Fact]
    public void Domain_DoesNotDependOnOtherLayersOrFrameworks()
    {
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Liveforge.Application",
                "Liveforge.Infrastructure",
                "Liveforge.Api",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "StackExchange.Redis")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    [Fact]
    public void Application_DoesNotDependOnInfrastructureOrApi()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Liveforge.Infrastructure",
                "Liveforge.Api",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "StackExchange.Redis")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    private static string FailingTypes(NetArchTest.Rules.TestResult result) =>
        string.Join(", ", result.FailingTypeNames ?? []);
}
