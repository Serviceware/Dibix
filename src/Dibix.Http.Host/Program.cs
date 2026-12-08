using System;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Dibix.Hosting.Abstractions.Data;
using Dibix.Hosting.Abstractions.Diagnostics;
using Dibix.Http.Server;
using Dibix.Http.Server.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.LoggingExtensions;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Dibix.Http.Host
{
    public sealed class Program
    {
        private static async Task Main(string[] args)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
            IConfigurationRoot configuration = builder.Configuration;
            IServiceCollection services = builder.Services;

            bool isDevelopment = builder.Environment.IsDevelopment();
            _ = Boolean.TryParse(builder.WebHost.GetSetting("UseIISIntegration"), out bool runningInIIS);

            const string mcpPath = "/mcp";
            // RFC 9728 §3.1 well-known path. The MCP library keeps its own copy private
            // (McpAuthenticationHandler.DefaultResourceMetadataPath), so it can't be reused here.
            const string resourceMetadataPath = "/.well-known/oauth-protected-resource";
            IConfigurationSection hostingConfigurationSection = configuration.GetSection(HostingOptions.ConfigurationSectionName);
            HostingOptions hostingOptions = hostingConfigurationSection.Bind<HostingOptions>();

            void ConfigureLogging(ILoggingBuilder logging)
            {
                if (hostingOptions.UseStdio)
                    logging.AddConsole(x => x.LogToStandardErrorThreshold = LogLevel.Trace);
                else
                    logging.AddSimpleConsole(y => y.TimestampFormat = "\x1B[1'm'\x1B[37'm'[yyyy-MM-dd HH:mm:ss.fff]\x1B[39'm'\x1B[22'm' ");

                logging.Configure(y => y.ActivityTrackingOptions = ActivityTrackingOptions.None);
                logging.AddEventLogOptions();
            }

            // Prepare logging, that can be used to log during bootstrapping before the host is built
            using ILoggerFactory globalLoggerFactory = LoggerFactory.Create(logging =>
            {
                logging.AddDefaults(configuration);
                ConfigureLogging(logging);
            });

            services.AddLogging(ConfigureLogging);
            services.AddHttpLoggingWithSensitiveRequestHeaders(configuration);
            builder.AddOpenTelemetry(defaultServiceName: "Dibix.Http.Host", (x, options) => x.AddAspNetCoreInstrumentation(y => BaggageSpanAttributeEnricher.Register(y, options.BaggageSpanAttributes)), x => x.AddAspNetCoreInstrumentation());

            services.AddSingleton<IDatabaseConnectionFactory, DefaultDatabaseConnectionFactory>()
                    .AddScoped<DbConnection>(x => x.GetRequiredService<IDatabaseConnectionFactory>().Create())
                    .AddScoped<IDatabaseConnectionResolver, DependencyInjectionDatabaseConnectionResolver>()
                    .AddScoped<IDatabaseAccessorFactory, ScopedDatabaseAccessorFactory>()
                    .AddScoped<DatabaseScope>()
                    .AddScoped<CreateDatabaseLogger>(x => () => x.GetRequiredService<ILoggerFactory>().CreateLogger(x.GetRequiredService<DatabaseScope>().InitiatorFullName))
                    .AddSingleton<IHttpApiDiscoveryStrategy, AssemblyLoadContextArtifactPackageHttpApiDiscoveryStrategy>()
                    .AddSingleton<IHttpApiRegistry>(z => HttpApiRegistry.Discover(z.GetRequiredService<IHttpApiDiscoveryStrategy>()))
                    .AddSingleton<IEndpointUrlBuilder, AssemblyEndpointConfigurationUrlBuilder>()
                    .AddSingleton<IEndpointMetadataProvider, AssemblyEndpointMetadataProvider>()
                    .AddSingleton<IEndpointImplementationProvider, DefaultEndpointImplementationProvider>()
                    .AddSingleton<IEndpointRegistrar, HttpEndpointRegistrar>()
                    .AddSingleton<IEndpointRegistrar, McpEndpointRegistrar>()
                    .AddSingleton<IAuthorizationHandlerContextFactory, EndpointAuthorizationHandlerContextFactory>()
                    .AddScoped<IParameterDependencyResolver, ParameterDependencyResolver>()
                    .AddScoped<IHttpActionDelegator, HttpActionDelegator>()
                    .AddScoped<IActionNameProvider, ActionNameProvider>()
                    .AddTransient<IClaimsTransformation, ComposableClaimsTransformation>()
                    .AddScoped<IJwtAudienceProvider, EndpointJwtAudienceProvider>()
                    .AddScoped<EndpointMetadataContext>()
                    .AddTransient<IPostConfigureOptions<JsonOptions>, JsonPostConfigureOptions>()
                    .AddSingleton<IControllerActivator, NotSupportedControllerActivator>();

            if (runningInIIS)
                services.AddHostedService<PackageMonitorService>();

            services.AddProblemDetailsWithMapping()
                    .Map<DatabaseAccessException>(x => x.InnerException is BadHttpRequestException, (x, y) =>
                    {
                        // Sample: 'Request body too large'
                        // The exception is thrown by Kestrel during a running SqlCommand, because streaming is involved
                        // Therefore we are not interested in sql-to-http status code mapping here, but rather unwrap the original exception
                        BadHttpRequestException badRequestException = (BadHttpRequestException)y.InnerException!;
                        x.Detail = badRequestException.Message;
                    })
                    .Map<DatabaseAccessException>(x => x.IsClientError, (x, y) =>
                    {
                        x.Detail = y.ErrorMessage;
                        x.Extensions["code"] = y.ErrorCode;
                    })
                    .Map<HttpRequestExecutionException>(x => x.IsClientError, (x, y) =>
                    {
                        x.Detail = y.ErrorMessage;
                        x.Extensions["code"] = y.ErrorCode;
                    });

            IConfigurationSection authenticationConfigurationSection = configuration.GetSection(AuthenticationOptions.ConfigurationSectionName);
            AuthenticationOptions authenticationOptions = authenticationConfigurationSection.Bind<AuthenticationOptions>();

            services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.ConfigurationSectionName))
                    .Configure<HostingOptions>(hostingConfigurationSection)
                    .Configure<AuthenticationOptions>(authenticationConfigurationSection)
                    .Configure<CorsOptions>(configuration.GetSection(CorsOptions.ConfigurationSectionName))
                    .Configure<HttpLoggingOptions>(configuration.GetSection("HttpLogging"));

            // PoC: Set audience based on request
            /*
            services.AddScoped<IOptionsMonitor<JwtBearerOptions>, OptionsMonitor<JwtBearerOptions>>()
                    .AddScoped<IOptionsMonitorCache<JwtBearerOptions>, OptionsCache<JwtBearerOptions>>()
                    .AddSingleton<IPostConfigureOptions<JwtBearerOptions>, ScopedJwtBearerPostConfigureOptions>()
                    .AddScoped<IOptionsFactory<JwtBearerOptions>, ScopedJwtBearerOptionsFactory>();
            */

            if (authenticationOptions.Authority == null)
                throw new InvalidOperationException($"Property not configured: {authenticationConfigurationSection.Key}:{nameof(authenticationOptions.Authority)}");

            services.AddAuthentication()
                    .AddJwtBearer(x =>
                    {
                        x.Authority = authenticationOptions.Authority;
                        x.Audience = authenticationOptions.Audience;
                        x.RequireHttpsMetadata = !isDevelopment || Equals(authenticationOptions.Authority?.StartsWith("http:", StringComparison.OrdinalIgnoreCase), false);
                        x.TokenValidationParameters.ValidateAudience = authenticationOptions.ValidateAudience;
                    })
                    .AddScheme<McpAuthenticationOptions, NoPathBaseMcpAuthenticationHandler>(McpAuthenticationDefaults.AuthenticationScheme, McpAuthenticationDefaults.DisplayName, x =>
                    {
                        Uri resource;
                        if (isDevelopment)
                        {
                            string? urls = builder.WebHost.GetSetting(WebHostDefaults.ServerUrlsKey);
                            if (urls == null)
                                throw new InvalidOperationException($"Host setting not configured: {WebHostDefaults.ServerUrlsKey}");

                            Uri serverUrl = urls.Split(';')
                                                .Select(y => new Uri($"{y}/"))
                                                .OrderByDescending(y => y.Scheme == "http") // Avoid certificate issues in VSCode which is our preferred MCP test client
                                                .First();

                            // AdditionalPathPrefix mirrors ApplicationBaseAddress (the IIS PathBase) for local testing, so the
                            // resource identifier must include it to match the address the client actually connects to.
                            resource = hostingOptions.AdditionalPathPrefix != null
                                ? new Uri(serverUrl, new Uri($"{hostingOptions.AdditionalPathPrefix.Trim('/')}/", UriKind.Relative))
                                : serverUrl;
                        }
                        else
                        {
                            string externalHostname = hostingOptions.ExternalHostName ?? throw new InvalidOperationException($"Property not configured: {hostingConfigurationSection.Key}:{nameof(hostingOptions.ExternalHostName)}");
                            resource = new Uri($"https://{externalHostname}{hostingOptions.ApplicationBaseAddress?.TrimEnd('/')}/");
                        }

                        x.ResourceMetadata = new ProtectedResourceMetadata
                        {
                            Resource = new Uri(resource, new Uri(mcpPath.TrimStart('/'), UriKind.Relative)).ToString(),
                            AuthorizationServers = { authenticationOptions.Authority },
                            ScopesSupported = ["openid"],
                            ResourceName = $"{hostingOptions.EnvironmentName ?? "Dibix"} MCP Server",
                        };

                        // The .well-known document must be advertised and served at the host ROOT: VSCode/MCP reject any
                        // discovery URL whose path does not start with /.well-known/oauth-protected-resource
                        // (https://github.com/microsoft/vscode/issues/256236). NoPathBaseMcpAuthenticationHandler strips the
                        // PathBase from the challenge to root the advertised URL, and the ApplicationBaseAddress is re-appended
                        // here as a path SUFFIX (/.well-known/oauth-protected-resource/<appbase>) rather than a prefix.
                        // The suffix is not cosmetic - it is the per-backend discriminator: when several backends share one host,
                        // a root-level ARR / reverse-proxy rule can only route the (rooted) .well-known request to the correct
                        // backend by this segment. Because the MCP server itself announces this URL (in the challenge and the
                        // served document), the backend must emit this exact form; it cannot be bridged by proxy config alone.
                        if (hostingOptions.ApplicationBaseAddress != null)
                            x.ResourceMetadataUri = new Uri($"{resourceMetadataPath}{hostingOptions.ApplicationBaseAddress.TrimEnd('/')}", UriKind.Relative);
                    });

            services.AddAuthorization(x =>
            {
                x.AddPolicy(JwtBearerDefaults.AuthenticationScheme, y => y.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                                                                          .RequireAuthenticatedUser());
                x.AddPolicy(McpAuthenticationDefaults.AuthenticationScheme, y => y.AddAuthenticationSchemes(McpAuthenticationDefaults.AuthenticationScheme)
                                                                                  .RequireAuthenticatedUser());
            });

            services.AddTransient<ICorsPolicyProvider, CorsPolicyProvider>();
            services.AddCors(x =>
            {
                x.AddDefaultPolicy(y => y.AllowCredentials()
                                         .AllowAnyHeader()
                                         .WithMethods("GET", "POST")
                                         // ETag is not a CORS-safelisted response header, but needed by clients for conditional requests (If-None-Match)
                                         .WithExposedHeaders(HeaderNames.ETag)
                    // See additional configuration in CorsPolicyProvider
                    /*.WithOrigins(corsOptions.AllowedOrigins ?? Array.Empty<string>())*/);
            });
            services.AddHsts(x =>
            {
                x.Preload = true;
                x.IncludeSubDomains = true;
                x.MaxAge = TimeSpan.FromDays(730); // 2 years => https://hstspreload.org/
            });
            services.AddResponseCompression(x =>
            {
                // Compression is only applied to actions that explicitly opt in via 'compress: true' (see UseWhen below).
                // That opt-in is the decision, so ASP.NET Core must not silently skip compression afterwards:

                // ASP.NET Core disables compression over HTTPS by default as a conservative precaution against BREACH,
                // which only applies to responses that reflect attacker-controlled input next to a secret in the body.
                // Compressing HTTPS responses is otherwise common practice, so honor the explicit opt-in here as well.
                x.EnableForHttps = true;

                // By default only a fixed list of text-based MIME types (JSON, HTML, XML, ...) is compressed,
                // which would ignore 'compress: true' on actions returning, for example, a PDF file response.
                x.MimeTypes = ["*/*"];
            });

            // Signals when deferred endpoint/tool registration is complete (stdio mode only)
            TaskCompletionSource stdioInitializationComplete = new TaskCompletionSource();
            IMcpServerBuilder mcpBuilder = services.AddMcpServer();
            if (hostingOptions.UseStdio)
            {
                mcpBuilder.WithStdioServerTransport();

                // Claude Desktop sends tools/list immediately after initialize, before our slow
                // package-loading registration can complete. Block the response until ready.
                // TODO: This just serves as intermediate step to enable MCP support for Claude Desktop. A lot of this bootstrapping especially web server stuff should be skipped when in stdio mode.
                mcpBuilder.WithListToolsHandler(async (context, cancellationToken) =>
                {
                    await stdioInitializationComplete.Task.WaitAsync(TimeSpan.FromSeconds(30L), cancellationToken).ConfigureAwait(false);
                    McpServerOptions options = context.Server.Services!.GetRequiredService<IOptions<McpServerOptions>>().Value;
                    return new ListToolsResult { Tools = [.. options.ToolCollection?.Select(t => t.ProtocolTool) ?? []] };
                });
            }
            else
            {
                mcpBuilder.WithHttpTransport();
            }

            IHttpHostExtensionRegistrar? hostExtensionRegistrar = HttpHostExtensionRegistrar.Register(hostingOptions, services, globalLoggerFactory, configuration);

            WebApplication app = builder.Build();

            ILogger logger = app.Logger;

            logger.LogInformation("Application running at address: {applicationBase address}", hostingOptions.ApplicationBaseAddress ?? "/");
            logger.LogInformation("Additional path prefix: {additionalPathPrefix}", hostingOptions.AdditionalPathPrefix ?? "<none>");

            if (hostingOptions.AdditionalPathPrefix != null)
            {
                app.UsePathBase(hostingOptions.AdditionalPathPrefix);
            }
            app.UseMiddleware<DiagnosticsMiddleware>();
            app.UseHttpLogging();
            app.UseIdentityLogging(configuration);
            app.UseExceptionHandler(new ExceptionHandlerOptions
            {
                StatusCodeSelector = x => x switch
                {
                    DatabaseAccessException { InnerException: BadHttpRequestException badRequestException } => badRequestException.StatusCode,
                    DatabaseAccessException databaseAccessException => (int)databaseAccessException.HttpStatusCode,
                    HttpRequestExecutionException httpRequestExecutionException => (int)httpRequestExecutionException.StatusCode,
                    _ => StatusCodes.Status500InternalServerError
                },
                SuppressDiagnosticsCallback = x => x.Exception switch
                {
                    DatabaseAccessException databaseAccessException => databaseAccessException.IsClientError,
                    HttpRequestExecutionException httpRequestExecutionException => httpRequestExecutionException.IsClientError,
                    _ => false
                }
            });
            app.UseRouting();
            app.UseWhen(x => x.TryGetEndpointDefinition()?.ActionDefinition.Compress == true, x => x.UseResponseCompression());
            app.UseMiddleware<DatabaseScopeMiddleware>();
            app.UseMiddleware<EndpointMetadataMiddleware>(mcpPath);
            app.UseCors();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseHsts();

            if (!hostingOptions.UseStdio)
            {
                app.MapMcp(mcpPath)
                   .RequireAuthorization(McpAuthenticationDefaults.AuthenticationScheme);
            }

            if (isDevelopment)
            {
                app.MapGet("/configuration", () => ConfigurationSerializer.DumpConfiguration(configuration));
            }

            app.Services.GetServices<IEndpointRegistrar>().Each(x => x.Register(app));

            stdioInitializationComplete.SetResult();

            if (hostExtensionRegistrar != null)
                await hostExtensionRegistrar.Configure(app).ConfigureAwait(false);

            await app.RunAsync().ConfigureAwait(false);
        }
    }
}