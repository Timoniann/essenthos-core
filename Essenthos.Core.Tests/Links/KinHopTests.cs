using Essenthos.Core.Loading.Links;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// The hop from Kulish's Ukrainian to Ohienko's by the words both write (TSK-2072): the spellings meet, a repeated function word
/// is taken only where its neighbours say which occurrence it is, and the model's answer stands where the two disagree.
/// </summary>
public class KinHopTests
{
    private static string[] Words(string verse) => verse.Split(' ');

    private static Dictionary<string, string> Matched(string source, string target)
    {
        var (s, t) = (Words(source), Words(target));
        return KinHop.Align(s, t).ToDictionary(m => $"{m.Source + 1}:{s[m.Source]}", m => $"{m.Target + 1}:{t[m.Target]}");
    }

    [Theory]
    [InlineData("сьвіт", "світ")]
    [InlineData("Египту", "Єгипту")]
    [InlineData("Йорданї", "Йордані")]
    [InlineData("царь", "цар")]
    public void KulishsSpellingMeetsTheModernOne(string kulish, string ohienko) =>
        KinHop.Fold(kulish).Should().Be(KinHop.Fold(ohienko));

    [Fact]
    public void ContentWordsMatchByFormStemAndBeginning()
    {
        KinHop.Alike("Каїна", "Каїна").How.Should().Be(KinHop.Match.Same);
        KinHop.Alike("Еву", "Єву").How.Should().Be(KinHop.Match.Folded);
        KinHop.Alike("послам", "послів").Score.Should().BeGreaterThan(0.75);
        KinHop.Alike("вродила", "породила").How.Should().Be(KinHop.Match.Alike);
        KinHop.Alike("собі", "тобі").Score.Should().Be(0);
        KinHop.Alike("вона", "вони").Score.Should().Be(0);
    }

    /// <summary>Genesis 4:1, Kulish and Ohienko.</summary>
    [Fact]
    public void AVerseMatchesItsSharedWordsInOrder()
    {
        var matched = Matched(
            "І взнав чоловік Еву жінку свою і завагонївши вона вродила Каїна і промовила",
            "І пізнав Адам Єву жінку свою і вона завагітніла і породила Каїна і сказала");

        matched.Should().Contain("4:Еву", "4:Єву").And.Contain("5:жінку", "5:жінку").And.Contain("11:Каїна", "12:Каїна")
            .And.Contain("10:вродила", "11:породила");
        matched.Should().NotContainKey("2:взнав");
    }

    /// <summary>
    /// Four «і» on each side: each is taken beside the content word matched to the word beside its partner, never by its form
    /// alone.
    /// </summary>
    [Fact]
    public void ARepeatedConjunctionGoesToTheOneBesideTheSameWord()
    {
        var matched = Matched("і темрява лежала і дух Божий", "і дух Божий ширяв і темрява була");

        matched.Should().Contain("1:і", "5:і").And.Contain("4:і", "1:і");
    }

    [Fact]
    public void AFunctionWordWithNothingToStandBesideIsLeft()
    {
        var matched = Matched("і він і вона", "і ми і ви");

        matched.Should().BeEmpty();
    }

    [Fact]
    public void AWordWrittenApartFollowsTheWordBeforeIt()
    {
        var matched = Matched("носити му вас", "носитиму вас");

        matched.Should().Contain("1:носити", "1:носитиму").And.Contain("2:му", "1:носитиму");
    }

    [Fact]
    public void BothReadingsAgreeingAreSurerThanEitherAndTheModelStandsAgainstTheForms()
    {
        var joined = KinHop.Join(
            [(1, 10, 0.6), (2, 20, 0.5)],
            [(1, 10, 0.9), (2, 21, 1.0), (3, 30, 0.8)]);

        joined.Should().BeEquivalentTo(new (long, long, double)[] { (1, 10, 1 - (0.4 * 0.1)), (2, 20, 0.5), (3, 30, 0.8) },
            options => options.Using<double>(c => c.Subject.Should().BeApproximately(c.Expectation, 1e-9)).WhenTypeIs<double>());
    }
}
