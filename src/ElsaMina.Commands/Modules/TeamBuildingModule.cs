using Autofac;
using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Modules;

public class TeamBuildingModule : Module
{
    private const string MODEL = "TeamBuilderV1";

    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);

        builder.RegisterInstance(new TeamBuilderOptions(Path.Join(AppContext.BaseDirectory, "Models", MODEL)));
        builder.RegisterType<OnnxTeamNetworks>().As<ITeamNetworks>().SingleInstance();
        builder.RegisterType<TeamBuilderResources>().As<ITeamBuilderResources>().SingleInstance();
        builder.RegisterType<TeamGenerator>().As<ITeamGenerator>().SingleInstance();
        builder.RegisterType<SetFinisher>().As<ISetFinisher>().SingleInstance();
        builder.RegisterType<WinPredictor>().As<IWinPredictor>().SingleInstance();
        builder.RegisterType<TeamReader>().As<ITeamReader>().SingleInstance();
        builder.RegisterType<TeamBuilderService>().As<ITeamBuilderService>().SingleInstance();

        builder.RegisterCommand<BuildTeamCommand>();
        builder.RegisterCommand<WinChanceCommand>();
    }
}
