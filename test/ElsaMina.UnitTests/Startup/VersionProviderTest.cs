using ElsaMina.Console;

namespace ElsaMina.UnitTests.Startup;

[TestFixture]
public class VersionProviderTest
{
    [TestCase("7.4.0+5f2c1e9d", "7.4.0")]
    [TestCase("0.0.0-dev+5f2c1e9d", "0.0.0-dev")]
    [TestCase("7.4.0", "7.4.0")]
    [TestCase("", "")]
    public void Test_FromInformationalVersion_ShouldDropTheBuildMetadata(string informationalVersion,
        string expectedVersion)
    {
        Assert.That(VersionProvider.FromInformationalVersion(informationalVersion), Is.EqualTo(expectedVersion));
    }

    [Test]
    public void Test_Version_ShouldBeTheStampedVersion_WithoutTheCommit()
    {
        var version = new VersionProvider().Version;

        Assert.That(version, Is.Not.Empty.And.Not.Contain("+"));
    }
}
