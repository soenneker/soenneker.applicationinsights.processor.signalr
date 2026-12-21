using System;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using System.Diagnostics;

namespace Soenneker.ApplicationInsights.Processor.SignalR;

public sealed class SignalRTelemetryProcessor : IStartupFilter
{
    private readonly bool _suppress;
    private readonly bool _preserveNegotiation;
    private readonly bool _preserveAuthenticationRefresh;
    private readonly PathString[] _prefixes;

    public SignalRTelemetryProcessor() : this(Options.Create(new SignalRTelemetryOptions())) { }

    public SignalRTelemetryProcessor(IOptions<SignalRTelemetryOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        SignalRTelemetryOptions value = options.Value;
        _suppress = value.SuppressHubRequests;
        _preserveNegotiation = value.PreserveNegotiation;
        _preserveAuthenticationRefresh = value.PreserveAuthenticationRefresh;
        _prefixes = (PathString[])(value.HubPathPrefixes ?? throw new ArgumentException("Hub path prefixes are required.")).Clone();
        foreach (PathString prefix in _prefixes)
        {
            if (!prefix.HasValue || prefix.Value == "/")
                throw new ArgumentException("Hub prefixes must be non-root paths.");
        }
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!_suppress || _prefixes.Length == 0)
            return next;

        return ConfigureSuppression(next);
    }

    private Action<IApplicationBuilder> ConfigureSuppression(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use((context, continuation) =>
            {
                if (ShouldSuppress(context) && context.Features.Get<IHttpActivityFeature>()?.Activity is { } activity)
                {
                    activity.IsAllDataRequested = false;
                    activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
                }
                return continuation(context);
            });
            next(app);
        };
    }

    private bool ShouldSuppress(HttpContext context)
    {
        PathString path = context.Request.Path;
        foreach (PathString prefix in _prefixes)
        {
            if (!path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            ReadOnlySpan<char> endpoint = path.Value.AsSpan().TrimEnd('/');
            return !((_preserveNegotiation && endpoint.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase)) ||
                     (_preserveAuthenticationRefresh && endpoint.EndsWith("/refresh", StringComparison.OrdinalIgnoreCase)));
        }

        return false;
    }
}
