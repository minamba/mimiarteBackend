using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Mimiarte.Services.Marketing
{
    /// <summary>Une seule ligne dans Program.cs : <c>builder.Services.AddMetaCapi(builder.Configuration);</c></summary>
    public static class MetaCapiRegistration
    {
        public static IServiceCollection AddMetaCapi(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<MetaCapiOptions>(configuration.GetSection(MetaCapiOptions.Section));
            services.AddMemoryCache();
            services.AddHttpContextAccessor();
            services.AddSingleton<IMetaCapiTokenProvider, MetaCapiTokenProvider>();
            services.AddSingleton<MetaCapiQueue>();
            services.AddSingleton<IMetaCapiTracker, MetaCapiTracker>();
            services.AddHttpClient(HttpMetaCapiTransport.ClientName, c => c.Timeout = TimeSpan.FromSeconds(15));
            services.AddSingleton<IMetaCapiTransport, HttpMetaCapiTransport>();
            services.AddHostedService<MetaCapiSender>();
            return services;
        }
    }
}
