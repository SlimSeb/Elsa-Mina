using Autofac;
using ElsaMina.Battles;
using ElsaMina.Console.Startup;
using ElsaMina.Core;
using ElsaMina.Core.Handlers;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Dispatch;
using ElsaMina.Core.Services.Lifecycle;
using NSubstitute;

namespace ElsaMina.UnitTests.Startup;

/// <summary>
/// The container of a bot playing on pkmn.bot: the battle bot alone, without the features and their database.
/// </summary>
public class ContainerBootstrapperArenaTest
{
    private IContainer _container;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var configuration = new Configuration { IsArena = true };
        configuration.UseArena("Gladion v1.1", "pka_token");

        _container = ContainerBootstrapper.Build(configuration, builder =>
        {
            builder.RegisterInstance(Substitute.For<IClient>()).As<IClient>();
        });
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _container.Dispose();
    }

    [Test]
    public void Test_Build_ShouldResolveRuntimeEntryPoints_WhenOnTheArena()
    {
        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_container.Resolve<IBot>(), Is.Not.Null);
            Assert.That(_container.Resolve<IIncomingMessageDispatcher>(), Is.Not.Null);
        }
    }

    [Test]
    public void Test_Build_ShouldResolveTheBattleHandlers_WhenOnTheArena()
    {
        // Arrange
        var handlerManager = _container.Resolve<IHandlerManager>();

        // Act
        handlerManager.Initialize();

        // Assert
        Assert.That(handlerManager.Handlers.Select(handler => handler.GetType()),
            Has.Member(typeof(BattleHandler)).And.Member(typeof(UpdateSearchHandler)));
    }

    [Test]
    public void Test_Build_ShouldRegisterNoFeatureCommand_WhenOnTheArena()
    {
        // Act
        var commands = _container.Resolve<ICommandRegistry>().Commands;

        // Assert
        Assert.That(commands.Select(command => command.GetType().Assembly), Has.All.EqualTo(typeof(BattleHandler).Assembly));
    }

    [Test]
    public void Test_Build_ShouldStartNoFeatureService_WhenOnTheArena()
    {
        // Act
        var participants = _container.Resolve<IEnumerable<IBotLifecycleParticipant>>().ToList();

        // Assert: the runtime's own (dex, templates, commands), none of the features' that need the database
        Assert.That(participants.Select(participant => participant.GetType().Assembly),
            Has.All.EqualTo(typeof(IBot).Assembly));
    }
}
