using Autofac;
using ElsaMina.Battles;
using ElsaMina.Cloud;
using ElsaMina.Cloud.S3;
using ElsaMina.Commands;
using ElsaMina.Core.Modules;
using ElsaMina.Core.Services.Config;
using ElsaMina.DataAccess;

namespace ElsaMina.Console.Startup;

public static class ContainerBootstrapper
{
    /// <param name="configuration">Les paramètres lus depuis config.json</param>
    /// <param name="overrides">Registrations appliquées en dernier, qui écrasent les précédentes (pour que les tests stub l'infra)</param>
    public static IContainer Build(Configuration configuration, Action<ContainerBuilder> overrides = null)
    {
        var builder = new ContainerBuilder();
        builder.RegisterInstance(configuration)
            .As<IConfiguration>()
            .As<ICommandsConfiguration>()
            .As<IDatabaseConfiguration>()
            .As<IS3CredentialsProvider>()
            .As<IGoogleServiceAccountConfiguration>()
            .As<IBattlesConfiguration>()
            .SingleInstance();
        // pkmn.bot has no rooms or chat: only the battle bot runs there, without the features (and their database).
        // DataAccess stays registered: only used on demand (rooms, saved teams), it needs no database to start
        var withFeatures = !configuration.IsArena;
        builder.RegisterModule<DataAccessModule>();
        if (withFeatures)
        {
            builder.RegisterModule<CloudModule>();
        }

        builder.RegisterModule<CoreModule>();
        builder.RegisterModule<BattlesModule>();
        if (withFeatures)
        {
            builder.RegisterModule<CommandModule>();
        }
        builder.RegisterType<VersionProvider>().As<IVersionProvider>();
        overrides?.Invoke(builder);
        return builder.Build();
    }
}
