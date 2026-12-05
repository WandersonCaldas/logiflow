namespace LogiFlow.Api.Infrastructure;

public sealed class LogiFlowOptions
{
    public const string Section = "LogiFlow";

    public DatabaseOptions Database { get; set; } = new();
    public SecretsOptions Secrets { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();
    public ScannerOptions Scanner { get; set; } = new();
    public AuthOptions Auth { get; set; } = new();

    /// <summary>Origens públicas aceitas em Origin (CSRF), separadas por vírgula; a primeira é usada em links.</summary>
    public string PublicOrigin { get; set; } = "http://localhost:7100";

    /// <summary>Chaves de Data Protection (cifra de segredos TOTP). Volume persistente próprio, fora do repositório.</summary>
    public string DataProtectionDir { get; set; } = "/var/lib/logiflow/keys";

    /// <summary>Desliga BackgroundServices (testes controlam o worker manualmente).</summary>
    public bool WorkersEnabled { get; set; } = true;
}

public sealed class DatabaseOptions
{
    public string Host { get; set; } = "postgres";
    public int Port { get; set; } = 5432;
    public string Name { get; set; } = "logiflow";
    public string RuntimeUser { get; set; } = "logiflow_runtime";
    public string MigratorUser { get; set; } = "logiflow_migrator";
    public int MaxPoolSize { get; set; } = 50;
}

public sealed class SecretsOptions
{
    /// <summary>Diretório de arquivos de segredo (um valor por arquivo).</summary>
    public string Dir { get; set; } = "/run/secrets/logiflow";

    public string Read(string name)
    {
        var path = Path.Combine(Dir, name);
        if (!File.Exists(path)) throw new InvalidOperationException($"Segredo ausente: {name}");
        return File.ReadAllText(path).Trim();
    }

    public string PathOf(string name) => Path.Combine(Dir, name);
}

public sealed class StorageOptions
{
    public string Endpoint { get; set; } = "http://minio:9000";
    public string QuarantineBucket { get; set; } = "lf-quarantine";
    public string FilesBucket { get; set; } = "lf-files";
    public string ArtifactsBucket { get; set; } = "lf-artifacts";
    /// <summary>Prefixo de chave (isola execuções de teste no mesmo MinIO).</summary>
    public string KeyPrefix { get; set; } = "";
}

public sealed class ScannerOptions
{
    public string Host { get; set; } = "scan";
    public int Port { get; set; } = 3310;
    public int TimeoutSeconds { get; set; } = 60;
}

public sealed class AuthOptions
{
    public string Issuer { get; set; } = "logiflow";
    public string Audience { get; set; } = "logiflow-api";
    public int AccessTokenMinutes { get; set; } = 10;
    public int RefreshIdleHours { get; set; } = 12;
    public int RefreshAbsoluteDays { get; set; } = 7;
    /// <summary>MFA obrigatório para perfis privilegiados (RN-02-04). Desligado só em Development.</summary>
    public bool EnforceMfa { get; set; } = true;
    /// <summary>Cookies Secure. Em dev via http://localhost os navegadores aceitam Secure.</summary>
    public bool SecureCookies { get; set; } = true;
    /// <summary>Somente testes automatizados: desliga limites de taxa globais.</summary>
    public bool DisableRateLimits { get; set; }
}
