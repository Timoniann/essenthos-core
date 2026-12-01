using Essenthos.Core.Context;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Records;

/// <summary>
/// A stated year of 0 names no year of the common era, so a date that gives only that fails by name; one that
/// also gives its year from creation is placed by that year, as the integrity check lets it stand (PRB-2151).
/// </summary>
public sealed class StatedYearZeroTests
{
    [Fact]
    public void AStatedYearOfZeroWithAYearFromCreationIsPlacedByThatYear() =>
        ChronologySpans.Placed(year: 3000, statedYear: 0, zero: 4004).Should().Be(3000);

    [Fact]
    public void AStatedYearOfZeroAloneFailsByName() =>
        FluentActions.Invoking(() => ChronologySpans.Placed(year: null, statedYear: 0, zero: 4004))
            .Should().Throw<InvalidOperationException>().WithMessage("*year of the common era as 0*");
}
