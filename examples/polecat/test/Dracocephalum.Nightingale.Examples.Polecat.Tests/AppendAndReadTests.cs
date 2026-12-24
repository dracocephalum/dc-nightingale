using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.AppendAndRead;
using Dracocephalum.Nightingale.Examples.Polecat.Common;
using Shouldly;

namespace Dracocephalum.Nightingale.Examples.Polecat.Tests;

/// <summary>
/// The scenario as an integration test: the same code the program runs, against the local SQL
/// Server named by <c>NIGHTINGALE_SQLSERVER</c> or the local default, asserting the report.
/// </summary>
[Collection(SharedRun.Name)]
[Trait("Category", "Integration")]
public sealed class AppendAndReadTests(SharedRun.Fixture fixture)
{
    [Fact]
    public async Task RunAsync_ShouldCompleteEveryStepEndToEnd()
    {
        // Arrange
        var run = fixture.Run;

        // Act
        var report = await Scenario.RunAsync(run, TextWriter.Null, TestContext.Current.CancellationToken);

        // Assert
        report.AppendedRevision.ShouldBe(2);
        report.StreamRange.ShouldBe(StreamRange.From(StreamPositionKind.Revision, 0, 2));
        report.ReadForwards.ShouldBe(["order_placed", "order_paid", "order_shipped"]);
        report.ReadBackwards.ShouldBe(["order_shipped", "order_paid"]);
        report.CorrelationId.ShouldBe("checkout-1");
        report.ConflictActualRevision.ShouldBe(2);
        report.RetriedRevision.ShouldBe(2);
        report.MissingStreamState.ShouldBe(ReadState.StreamNotFound);
    }
}
