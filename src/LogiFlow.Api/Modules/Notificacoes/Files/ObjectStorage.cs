using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using LogiFlow.Api.Infrastructure;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Notificacoes.Files;

/// <summary>
/// Acesso S3 (MinIO) com credencial restrita da aplicação (arquivos s3_app_access/s3_app_secret), buckets privados e
/// chaves geradas pelo servidor. Nenhuma URL de objeto é exposta ao navegador.
/// </summary>
public sealed class ObjectStorage : IDisposable
{
    private readonly Lazy<AmazonS3Client> _client;
    private readonly StorageOptions _o;

    public ObjectStorage(IOptions<LogiFlowOptions> options)
    {
        var o = options.Value;
        _o = o.Storage;
        _client = new Lazy<AmazonS3Client>(() => new AmazonS3Client(
            new BasicAWSCredentials(o.Secrets.Read("s3_app_access"), o.Secrets.Read("s3_app_secret")),
            new AmazonS3Config
            {
                ServiceURL = _o.Endpoint,
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1",
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                Timeout = TimeSpan.FromSeconds(60),
                MaxErrorRetry = 2,
            }));
    }

    public string Quarantine => _o.QuarantineBucket;
    public string Files => _o.FilesBucket;
    public string Artifacts => _o.ArtifactsBucket;

    /// <summary>Chave do objeto: prefixo de execução + tenant + ano + id (nunca caminho do usuário).</summary>
    public string KeyFor(Guid tenantId, Guid fileId, DateTimeOffset at) =>
        $"{_o.KeyPrefix}{tenantId:N}/{at:yyyy}/{fileId:N}";

    public async Task PutAsync(string bucket, string key, Stream content, string mime, CancellationToken ct)
    {
        content.Position = 0;
        await _client.Value.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket, Key = key, InputStream = content, ContentType = mime, AutoCloseStream = false,
            UseChunkEncoding = false, DisablePayloadSigning = false,
        }, ct);
    }

    /// <summary>Copia o objeto para um arquivo temporário (removido ao fechar).</summary>
    public async Task<FileStream> DownloadToTempAsync(string bucket, string key, CancellationToken ct)
    {
        using var res = await _client.Value.GetObjectAsync(bucket, key, ct);
        var tmp = TempFiles.Create();
        await res.ResponseStream.CopyToAsync(tmp, ct);
        tmp.Position = 0;
        return tmp;
    }

    /// <summary>Stream do objeto para download autenticado; o chamador descarta a resposta.</summary>
    public async Task<GetObjectResponse> OpenAsync(string bucket, string key, CancellationToken ct) =>
        await _client.Value.GetObjectAsync(bucket, key, ct);

    public async Task DeleteAsync(string bucket, string key, CancellationToken ct) =>
        await _client.Value.DeleteObjectAsync(bucket, key, ct);

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}

public static class TempFiles
{
    /// <summary>Arquivo temporário exclusivo, removido ao fechar.</summary>
    public static FileStream Create() => new(Path.Combine(Path.GetTempPath(), "lf-" + Guid.NewGuid().ToString("N")),
        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}
