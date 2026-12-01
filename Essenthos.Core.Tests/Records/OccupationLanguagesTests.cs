using Essenthos.Core.Loading.Encyclopedia;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Records;

public class OccupationLanguagesTests
{
    /// <summary>The shipped file names every occupation in every language the interface speaks, Portuguese included.</summary>
    [Fact]
    public void TheShippedOccupationFileIsValidAndNamesEveryOccupationInPortuguese()
    {
        var file = OccupationFiles.Read(TestResources.Shipped("Essenthos/person-occupations.json"));

        OccupationFiles.Validate(file);
        OccupationFiles.Languages.Should().Contain("por");
        file.Occupations.Should().OnlyContain(o => o.Labels["por"].Name.Length > 0);
    }
}
