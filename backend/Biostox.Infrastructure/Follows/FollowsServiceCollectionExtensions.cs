using Biostox.Application.Follows;
using Biostox.Application.Notes;
using Biostox.Infrastructure.Notes;
using Biostox.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Biostox.Infrastructure.Follows;

public static class FollowsServiceCollectionExtensions
{
    /// <summary>Follows, New and saved views: their store and New's reader over the development store. Private feeds, briefings, and notes on records.</summary>
    public static IServiceCollection AddBiostoxFollows(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IFollowStore, FollowStore>();
        services.AddScoped<IFeedReader, FeedReader>();
        services.AddScoped<IAlertStore, AlertStore>();
        services.AddScoped<INoteStore, NoteStore>();
        services.AddScoped<AlertContentReader>();
        services.AddScoped<BriefingWriter>();
        services.AddScoped<IBriefingStore, BriefingStore>();
        return services;
    }
}
