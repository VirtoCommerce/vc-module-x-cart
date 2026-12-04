using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GraphQL;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Settings;
using XCartSettings = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Data.Extensions;

/// <summary>
/// Bounds the work one GraphQL request can cause: list sizes and page sizes come from the module settings.
/// </summary>
public static class RequestLimitExtensions
{
    public const string RequestTooLargeErrorCode = "REQUEST_TOO_LARGE";

    public static Task EnsureRequestSizeAsync<T>(this IResolveFieldContext context, ICollection<T> entries, SettingDescriptor limitSetting)
    {
        return context.EnsureRequestSizeAsync(entries?.Count, limitSetting);
    }

    public static async Task EnsureRequestSizeAsync(this IResolveFieldContext context, int? count, SettingDescriptor limitSetting)
    {
        if (count is null or 0)
        {
            return;
        }

        var limit = await context.GetLimitAsync(limitSetting);
        if (count > limit)
        {
            throw new ExecutionError($"The request contains {count} entries, the maximum is {limit}.") { Code = RequestTooLargeErrorCode };
        }
    }

    public static async Task<int> ClampPageSizeAsync(this IResolveFieldContext context, int take)
    {
        var limit = await context.GetLimitAsync(XCartSettings.MaxSearchPageSize);

        return Math.Clamp(take, 0, limit);
    }

    private static async Task<int> GetLimitAsync(this IResolveFieldContext context, SettingDescriptor limitSetting)
    {
        var settingsManager = context.RequestServices?.GetService<ISettingsManager>();
        var limit = settingsManager != null
            ? await settingsManager.GetValueAsync<int>(limitSetting)
            : Convert.ToInt32(limitSetting.DefaultValue);

        return limit > 0 ? limit : Convert.ToInt32(limitSetting.DefaultValue);
    }
}
