using Microsoft.Extensions.DependencyInjection;
using PumpedStorageMonitoring.MessageQueue;
using SequenceOptimizer.Models;
using TorsionalObserver.Models;
using BlackStartEvaluator.Models;
using CavitationMonitor.Models;

namespace PumpedStorageMonitoring.ModuleConfiguration;

public static class ModuleServiceCollectionExtensions
{
    public static IServiceCollection AddMonitoringModules(this IServiceCollection services)
    {
        services.AddCoreModule();
        services.AddMessageQueueModule();
        services.AddCavitationMonitorModule();
        services.AddSequenceOptimizerModule();
        services.AddTorsionalObserverModule();
        services.AddBlackStartEvaluatorModule();

        return services;
    }

    private static IServiceCollection AddCoreModule(this IServiceCollection services)
    {
        return services;
    }

    private static IServiceCollection AddMessageQueueModule(this IServiceCollection services)
    {
        services.AddSingleton(typeof(IRequestResponseQueue<,>), typeof(RequestResponseQueue<,>));
        services.AddSingleton(typeof(IMessageQueue<>), typeof(InMemoryMessageQueue<>));

        return services;
    }

    private static IServiceCollection AddCavitationMonitorModule(this IServiceCollection services)
    {
        services.AddSingleton<CavitationMonitor.ICavitationAnalyzer, CavitationMonitor.CavitationAnalyzer>();
        services.AddSingleton(provider =>
            Microsoft.Extensions.Options.Options.Create(new CavitationSettings()));

        return services;
    }

    private static IServiceCollection AddSequenceOptimizerModule(this IServiceCollection services)
    {
        services.AddSingleton<SequenceOptimizer.ISequenceOptimizer, SequenceOptimizer.ParticleSwarmOptimizer>();
        services.AddHostedService(provider =>
            (SequenceOptimizer.ParticleSwarmOptimizer)provider.GetRequiredService<SequenceOptimizer.ISequenceOptimizer>());
        services.AddSingleton(provider =>
            Microsoft.Extensions.Options.Options.Create(new SynergisticControlSettings()));

        return services;
    }

    private static IServiceCollection AddTorsionalObserverModule(this IServiceCollection services)
    {
        services.AddSingleton<TorsionalObserver.ITorsionalObserver, TorsionalObserver.TorsionalObserverService>();
        services.AddHostedService(provider =>
            (TorsionalObserver.TorsionalObserverService)provider.GetRequiredService<TorsionalObserver.ITorsionalObserver>());
        services.AddSingleton(provider =>
            Microsoft.Extensions.Options.Options.Create(new TorsionalVibrationSettings()));

        return services;
    }

    private static IServiceCollection AddBlackStartEvaluatorModule(this IServiceCollection services)
    {
        services.AddSingleton<BlackStartEvaluator.IBlackStartEvaluator, BlackStartEvaluator.BlackStartEvaluatorService>();
        services.AddSingleton(provider =>
            Microsoft.Extensions.Options.Options.Create(new BlackStartSettings()));

        return services;
    }
}
