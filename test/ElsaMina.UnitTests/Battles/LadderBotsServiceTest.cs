using ElsaMina.Battles;
using ElsaMina.Core;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles;

public class LadderBotsServiceTest
{
    private IBot _bot;
    private LadderBotsService _service;

    [SetUp]
    public void SetUp()
    {
        _bot = Substitute.For<IBot>();
        _service = new LadderBotsService(_bot);
    }

    [TestCase(true, "|/noreply /allowbots")]
    [TestCase(false, "|/noreply /blockbots")]
    public void Test_SetBotsAllowed_ShouldSendShowdownsCommand(bool allowed, string expected)
    {
        // Act
        _service.SetBotsAllowed(allowed);

        // Assert
        _bot.Received(1).Send(expected);
    }

    [Test]
    public void Test_AreBotsAllowed_ShouldBeWhatTheServerLastSent()
    {
        // Act
        var before = _service.AreBotsAllowed;
        _service.OnSettingReceived(true);
        _service.OnSettingReceived(false);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Null);
            Assert.That(_service.AreBotsAllowed, Is.False);
        }
    }
}
