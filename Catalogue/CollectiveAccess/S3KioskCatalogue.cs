using tms_backend.Catalogue;
using Minio;
using tms_backend.Catalogue.CollectiveAccess;
using Microsoft.Extensions.Options;
using Minio.DataModel.Args;
using System.Reactive.Threading.Tasks;
using System.Reactive.Linq;

class S3KioskCatalogue : IKioskCatalogue
{
    private readonly IMinioClient _minioClient;
    private readonly IOptions<RemoteStorageOptions> _storageOptions;

    public S3KioskCatalogue(IOptions<RemoteStorageOptions> storageOptions, [FromKeyedServices("RemoteStorage")] IMinioClient minioClient)
    {
        _minioClient = minioClient;
        _storageOptions = storageOptions;
    }

    public async Task<IReadOnlyList<Kiosk>> ListAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        var args = new ListObjectsArgs()
        .WithBucket(_storageOptions.Value.DigitalObjectBucket)
        .WithPrefix($"{_storageOptions.Value.KioskFolder}/{search ?? ""}");
        var objects = await _minioClient.ListObjectsAsync(args, cancellationToken).ToList().ToTask();

        return [.. objects.Select(o => new Kiosk(StripKioskFilename(o.Key)))];
    }

    private static string StripKioskFilename(string filename)
    {
        var suffixIndex = filename.LastIndexOf(".qcow2");
        var prefixIndex = filename.LastIndexOf('/');
        return filename[(prefixIndex+1)..suffixIndex];
    }
}
