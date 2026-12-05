using System.Net;
using LogiFlow.Tests.Integration.Infrastructure;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Fundacao;

/// <summary>
/// Regressão: page, pageSize, sort e q chegam juntos a toda lista, qualquer que seja o nome do parâmetro na action
/// (antes, ?page=1 ou ?q= viravam prefixo do binder e a busca/paginação era ignorada).
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class PagingBindingTests(TestEnvironment env)
{
    [Theory]
    [InlineData("/api/v1/admin/filiais")]
    [InlineData("/api/v1/admin/depositos")]
    [InlineData("/api/v1/admin/usuarios")]
    [InlineData("/api/v1/admin/convites")]
    public async Task Search_and_paging_parameters_are_all_applied(string list)
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);

        var all = await ta.Api.GetJsonAsync($"{list}?page=1&pageSize=50");
        Assert.Equal(50, (int)all["pageSize"]!);

        foreach (var qs in new[] { "q=zzzz-inexistente", "page=1&q=zzzz-inexistente", "page=1&pageSize=50&q=zzzz-inexistente" })
        {
            var res = await ta.Api.GetJsonAsync($"{list}?{qs}");
            Assert.True((long)res["total"]! == 0, $"{list}?{qs} ignorou a busca");
        }

        var sized = await ta.Api.GetJsonAsync($"{list}?q=zz&pageSize=100&page=2");
        Assert.Equal(100, (int)sized["pageSize"]!);
        Assert.Equal(2, (int)sized["page"]!);
        await ta.Api.GetAsync($"{list}?page=1&pageSize=7").AssertStatusAsync(HttpStatusCode.BadRequest);
    }
}
