using SchoolManagement.API.Services;

namespace SchoolManagement.API.Tests;

public class StudentNameSimilarityTests
{
    [Theory]
    [InlineData("Abu Bakkar Yousaf", "Abubakar Yousaf")]
    [InlineData("Abu Bakkar Siddique", "Abubakkar Siddique")]
    [InlineData("M. Abdullah Khan", "Muhammad Abdullah")]
    [InlineData("Ahmad Ali", "Ahmad Ali Khan")]
    [InlineData("Hijab Zahra", "Hijab Zahra")]
    public void Similar_spelling_variants_match(string a, string b)
    {
        Assert.True(StudentService.NamesAreSimilar(a, b));
    }

    [Theory]
    [InlineData("Anam Fatima", "Ahmad Ali")]
    [InlineData("Zaira Noor", "Zunaisha Noor")]
    [InlineData("Sameer Khan", "Sameer Samiullah")]
    public void Different_students_do_not_match(string a, string b)
    {
        Assert.False(StudentService.NamesAreSimilar(a, b));
    }

    [Fact]
    public void Normalize_maps_common_aliases()
    {
        Assert.Equal("muhammad abdullah", StudentService.NormalizePersonName("M. Abdullah"));
        Assert.Equal("abubakar yousaf", StudentService.NormalizePersonName("Abu Bakkar Yousaf"));
        Assert.Equal("abubakar yousaf", StudentService.NormalizePersonName("Abubakar Yousaf"));
    }
}
