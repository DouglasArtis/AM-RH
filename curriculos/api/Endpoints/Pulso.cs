using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Api;

/// <summary>
/// O "pulso" que cada tela envia a cada 15 segundos: avisa qual ficha está aberta e devolve
/// (1) quem mais está com a mesma ficha aberta e (2) um número que muda quando algum dado é alterado.
/// Com isso a tela só recarrega as listas quando algo mudou. Tudo fica na memória do servidor:
/// reiniciar o site apenas zera os avisos e faz as telas recarregarem uma vez.
/// </summary>
public static partial class Pulso
{
    private sealed record Presenca(string Nome, string Ficha, DateTime Visto);

    /// <summary>Sem pulso por este tempo, a pessoa deixa de aparecer (aba fechada ou esquecida).</summary>
    private static readonly TimeSpan Validade = TimeSpan.FromSeconds(90);
    private static readonly ConcurrentDictionary<string, Presenca> Presentes = new();
    // Número que sobe a cada alteração. As telas guardam o último valor visto e só recarregam quando ele muda.
    private static long revisao = DateTime.UtcNow.Ticks; // muda a cada partida, então telas antigas recarregam

    [GeneratedRegex(@"^[a-z]{1,12}:\d{1,9}$")]
    private static partial Regex FormatoDaFicha();

    public static void Mapear(RouteGroupBuilder api) =>
        api.MapPost("/pulse", (PulsoEntrada entrada, HttpContext ctx) =>
        {
            var usuario = ctx.Atual();
            var agora = DateTime.UtcNow;
            // Só aceita o formato "tipo:número"; qualquer outra coisa conta como "nenhuma ficha aberta".
            var ficha = entrada.Ficha is { } f && FormatoDaFicha().IsMatch(f) ? f : "";
            foreach (var (login, p) in Presentes)
                if (agora - p.Visto > Validade) Presentes.TryRemove(login, out _);
            if (ficha.Length == 0) Presentes.TryRemove(usuario.Login, out _);
            else Presentes[usuario.Login] = new Presenca(usuario.Nome, ficha, agora);
            var outros = ficha.Length == 0
                ? []
                : Presentes.Where(x => x.Key != usuario.Login && x.Value.Ficha == ficha)
                    .Select(x => x.Value.Nome).Distinct().Order().ToList();
            return Results.Ok(new { rev = Interlocked.Read(ref revisao).ToString(), outros });
        });

    /// <summary>Chamado depois de qualquer alteração bem-sucedida. Interlocked soma de forma segura quando vários pedidos chegam juntos.</summary>
    public static void Mudou() => Interlocked.Increment(ref revisao);

    public static void Sair(string login) => Presentes.TryRemove(login, out _);

    /// <summary>Alterações são os pedidos que gravam algo; login, senha e o próprio pulso não contam.</summary>
    public static bool Altera(HttpContext ctx) =>
        !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method)
        && ctx.Request.Path.StartsWithSegments("/api")
        && ctx.Response.StatusCode < 400
        && !ctx.Request.Path.StartsWithSegments("/api/pulse") && !ctx.Request.Path.StartsWithSegments("/api/login")
        && !ctx.Request.Path.StartsWithSegments("/api/logout") && !ctx.Request.Path.StartsWithSegments("/api/password");
}

public record PulsoEntrada(string? Ficha);
