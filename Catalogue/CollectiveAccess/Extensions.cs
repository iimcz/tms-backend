using System.Globalization;
using tms_backend.Catalogue.CollectiveAccess.Models;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Minio;
using IMinioClientFactory = Minio.AspNetCore.IMinioClientFactory;
using MinioClientFactory = Minio.AspNetCore.MinioClientFactory;
using MinioOptions = Minio.AspNetCore.MinioOptions;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>Typed accessors for CollectiveAccess bundle values.</summary>
public static class BundleExtensions
{
    /// <summary>First value of the bundle, or empty string when absent.</summary>
    public static string GetOptionalBundleValue(this IList<Bundle> bundles, string bundleCode)
    {
        return bundles?.FirstOrDefault(b => b.Code == bundleCode)?.Values?.FirstOrDefault()?.Value ?? string.Empty;
    }

    public static int? GetOptionalBundleIntValue(this IList<Bundle> bundles, string bundleCode)
        => int.TryParse(bundles.GetOptionalBundleValue(bundleCode), out var result) ? result : null;

    public static uint? GetOptionalBundleUintValue(this IList<Bundle> bundles, string bundleCode)
        => uint.TryParse(bundles.GetOptionalBundleValue(bundleCode), out var result) ? result : null;

    public static DateOnly? GetOptionalBundleDateValue(this IList<Bundle> bundles, string bundleCode)
        => DateOnly.TryParse(bundles.GetOptionalBundleValue(bundleCode), out var result) ? result : null;

    public static long? GetOptionalBundleFileSizeValue(this IList<Bundle> bundles, string bundleCode)
        => ParseFileSize(bundles.GetOptionalBundleValue(bundleCode));

    /// <summary>
    /// Parses a file size string (e.g. "128 KiB", "1.5 GB", "2048") into a byte count.
    /// Supports both binary (KiB, MiB, ...) and decimal (KB, MB, ...) units.
    /// </summary>
    public static long? ParseFileSize(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        string trimmed = input.Trim();

        // Find where the numeric portion ends and the unit begins.
        int split = 0;
        while (split < trimmed.Length &&
               (char.IsDigit(trimmed[split]) || trimmed[split] == '.' || trimmed[split] == ','))
        {
            split++;
        }

        if (split == 0)
            throw new FormatException($"No numeric value found in '{input}'.");

        string numberPart = trimmed[..split].Replace(',', '.'); // accept "1,5" as well
        string unitPart = trimmed[split..].Trim();

        if (!double.TryParse(numberPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            throw new FormatException($"Invalid numeric value '{numberPart}' in '{input}'.");

        long multiplier = unitPart.ToUpperInvariant() switch
        {
            "" or "B" => 1L,
            "KB" => 1_000L,
            "MB" => 1_000L * 1_000,
            "GB" => 1_000L * 1_000 * 1_000,
            "TB" => 1_000L * 1_000 * 1_000 * 1_000,
            "PB" => 1_000L * 1_000 * 1_000 * 1_000 * 1_000,
            "KIB" => 1L << 10,
            "MIB" => 1L << 20,
            "GIB" => 1L << 30,
            "TIB" => 1L << 40,
            "PIB" => 1L << 50,
            _ => throw new FormatException($"Unknown size unit '{unitPart}' in '{input}'.")
        };

        return (long)(value * multiplier);
    }
}

public static class MinioServiceCollectionExtensions
{
    /// <summary>
    /// Adds a named MinIO client to the service collection as a keyed service.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="name">The key name for this client instance.</param>
    /// <param name="configureOptions">An action to configure the MinIO client options.</param>
    public static IServiceCollection AddKeyedMinio(
        this IServiceCollection services,
        string key,
        Action<MinioOptions> configure)
    {
        services.Configure(key, configure);
        services.TryAddSingleton<IMinioClientFactory, MinioClientFactory>();
        services.TryAddKeyedSingleton<IMinioClient>(key, (sp, key) => sp.GetRequiredService<IMinioClientFactory>().CreateClient((string)key));

        return services;
    }
}

public static class WebApplicationBuilderExtensions
{
    /// <summary>Registers CollectiveAccess options, GraphQL/search/item clients, the keyed MinIO client and the catalogue implementations.</summary>
    public static void UseCollectiveAccessServices(this WebApplicationBuilder builder)
    {
        // CollectiveAccess configuration
        builder.Services.AddOptionsWithValidateOnStart<CollectiveAccessOptions>()
            .Bind(builder.Configuration.GetSection(CollectiveAccessOptions.SectionName))
            .ValidateDataAnnotations();

        builder.Services.AddOptionsWithValidateOnStart<RemoteStorageOptions>()
            .Bind(builder.Configuration.GetSection(RemoteStorageOptions.SectionName))
            .ValidateDataAnnotations();

        // CollectiveAccess clients
        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient(CollectiveAccessGraphQLClient.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RedactLoggedHeaders(["Authorization"]);
        builder.Services.AddSingleton<CollectiveAccessAuth>();
        builder.Services.AddSingleton<CollectiveAccessGraphQLClient>();
        builder.Services.AddSingleton<SearchClient>();
        builder.Services.AddSingleton<ItemClient>();

        RemoteStorageOptions storageOptions = new();
        builder.Configuration.GetSection(RemoteStorageOptions.SectionName).Bind(storageOptions);
        builder.Services.AddKeyedMinio("RemoteStorage", options => {
            options.AccessKey = storageOptions.S3AccessKey;
            options.SecretKey = storageOptions.S3SecretKey;
            options.Endpoint = storageOptions.S3BaseUrl;
            options.Region = storageOptions.Region;
            options.ConfigureClient(client => {
               client.WithSSL();
            });
        });

        // Catalogue implementations using CollectiveAccess
        builder.Services.AddSingleton<IGameCatalogue, CollectiveAccessGameCatalogue>();
        builder.Services.AddSingleton<IKioskCatalogue, S3KioskCatalogue>();
        builder.Services.AddSingleton<IPackageUrlProvider, CollectiveAccessPackageUrlProvider>();
        builder.Services.AddProblemDetails();
    }
}
