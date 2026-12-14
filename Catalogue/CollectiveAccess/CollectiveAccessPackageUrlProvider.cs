using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;
using tms_backend.Catalogue.CollectiveAccess;
using tms_backend.Catalogue.CollectiveAccess.Models;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Package URL provider that constructs URLs for packages
/// using CollectiveAccess as the metadata source.
/// </summary>
public sealed class CollectiveAccessPackageUrlProvider : IPackageUrlProvider
{
    private readonly IOptions<RemoteStorageOptions> _options;
    private readonly ItemClient _itemClient;
    private readonly ILogger<CollectiveAccessPackageUrlProvider> _logger;
    private readonly IMinioClient _minioClient;

    public CollectiveAccessPackageUrlProvider(IOptions<RemoteStorageOptions> options, ItemClient itemClient, [FromKeyedServices("RemoteStorage")] IMinioClient minioClient, ILogger<CollectiveAccessPackageUrlProvider> logger)
    {
        _options = options;
        _itemClient = itemClient;
        _minioClient = minioClient;
        _logger = logger;
    }

    /// <summary>Presigned URL for the kiosk's <c>.qcow2</c> image; throws when the object is missing.</summary>
    public async Task<string> GetKioskUrlAsync(Kiosk kiosk, CancellationToken cancellationToken = default)
    {
        var objectId = $"{_options.Value.KioskFolder}/{kiosk.Id}.qcow2";
        var statArgs = new StatObjectArgs()
            .WithBucket(_options.Value.DigitalObjectBucket)
            .WithObject(objectId);

        // Since we have to return non-null value, when the object is not there, we want to throw.
        await _minioClient.StatObjectAsync(statArgs, cancellationToken);

        var args = new PresignedGetObjectArgs()
            .WithBucket(_options.Value.DigitalObjectBucket)
            .WithObject(objectId)
            .WithExpiry(360000);
        return await _minioClient.PresignedGetObjectAsync(args);
    }

    /// <summary>Presigned URL for the package's playable object in S3, resolved via CollectiveAccess metadata.</summary>
    public async Task<string> GetPackageUrlAsync(GamePackage package, CancellationToken cancellationToken = default)
    {
        // HACK: this is a current workaround since CA uses integer ids. In the future, when packages are collected from the archive, they might have string IDs.
        int id = int.Parse(package.Id);
        var caPackage = await _itemClient.GetGamePackage(id, cancellationToken);
        var repoId = caPackage.Bundles.GetOptionalBundleValue(BundleCodes.ObjectRepoObjectId);

        if (repoId == null)
            throw new ApplicationException("CA returned a digital object without repoId!");

        var objectId = $"{_options.Value.PlayableFolder}/{repoId}";
        var statArgs = new StatObjectArgs()
            .WithBucket(_options.Value.DigitalObjectBucket)
            .WithObject(objectId);

        await _minioClient.StatObjectAsync(statArgs, cancellationToken);

        var args = new PresignedGetObjectArgs()
            .WithBucket(_options.Value.DigitalObjectBucket)
            .WithObject(objectId)
            .WithExpiry(360000);
        return await _minioClient.PresignedGetObjectAsync(args);
    }
}
