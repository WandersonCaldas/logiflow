using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace LogiFlow.Tests.Integration.Fundacao;

/// <summary>
/// NT-17: documento OpenAPI gerado em container, restrito por ambiente, erro tipado e compatibilidade com a linha de base.
/// A linha de base fica em Contracts/openapi-v1.baseline.json; para atualizá-la (só acréscimos ou mudança aprovada),
/// rode a suíte com UPDATE_OPENAPI_BASELINE=1.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class OpenApiTests(TestEnvironment env)
{
    private static readonly string[] Methods = ["get", "post", "put", "patch", "delete"];

    [Fact]
    public async Task Api_reference_is_hidden_outside_development_unless_enabled()
    {
        using var http = env.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/referencia-api")).StatusCode);
    }

    [Fact]
    public async Task Document_is_valid_versioned_and_backward_compatible()
    {
        await using var exposed = env.Factory.WithWebHostBuilder(b => b.UseSetting("LogiFlow:ExposeApiReference", "true"));
        using var http = exposed.CreateClient();

        var res = await http.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var raw = await res.Content.ReadAsStringAsync();
        var doc = JsonNode.Parse(raw)!;
        Assert.StartsWith("3.", (string)doc["openapi"]!);
        Assert.Equal("LogiFlow API", (string?)doc["info"]!["title"]);

        var ops = Operations(doc);
        Assert.Contains("post /api/v1/auth/login", ops);
        Assert.Contains("post /api/v1/auth/refresh", ops);
        Assert.All(ops, op => Assert.Contains(" /api/v1/", op));

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/referencia-api")).StatusCode);

        var root = RepoRoot();
        var outDir = Path.Combine(root, "artifacts", "openapi");
        Directory.CreateDirectory(outDir);
        await File.WriteAllTextAsync(Path.Combine(outDir, "v1.json"), raw);

        var baselinePath = Path.Combine(root, "tests", "LogiFlow.Tests.Integration", "Contracts", "openapi-v1.baseline.json");
        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI_BASELINE") == "1" || !File.Exists(baselinePath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
            var list = new JsonArray(ops.Order(StringComparer.Ordinal).Select(o => (JsonNode)JsonValue.Create(o)!).ToArray());
            await File.WriteAllTextAsync(baselinePath, list.ToJsonString(new() { WriteIndented = true }) + "\n");
            return;
        }

        var baseline = JsonNode.Parse(await File.ReadAllTextAsync(baselinePath))!.AsArray().Select(n => (string)n!).ToList();
        var removed = baseline.Except(ops).ToList();
        Assert.True(removed.Count == 0, "Operações removidas sem versão nova da API: " + string.Join(", ", removed));
    }

    [Fact]
    public async Task Typed_error_is_problem_json_with_normative_code()
    {
        using var http = env.Factory.CreateClient();
        var res = await http.GetAsync("/api/v1/auth/sessao?inesperado=1");
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.False(string.IsNullOrEmpty((string?)body["code"]));
        Assert.Equal((int)res.StatusCode, (int?)body["status"]);
    }

    private static HashSet<string> Operations(JsonNode doc)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, item) in doc["paths"]!.AsObject())
            foreach (var m in Methods)
                if (item?[m] is not null) set.Add($"{m} {path}");
        return set;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LogiFlow.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}
