using System.Data.Common;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;

namespace Api;

/// <summary>
/// Tudo o que protege a aplicação, em duas etapas: Adicionar registra os serviços (cookie de login, chaves, limite de
/// pedidos) e Usar monta a fila de middlewares (tratamento de erro, cabeçalhos, HTTPS, CSRF, autorização). A ordem em
/// Usar importa: cada pedido atravessa a fila de cima para baixo.
/// Configurações lidas do appsettings.json: Seguranca:ExigirHttps (padrão true), LimiteGeralPorMinuto e LimiteLoginPorMinuto.
/// </summary>
public static class Seguranca
{
    // Tamanho máximo de um pedido: o maior arquivo aceito mais 1 MB para os demais campos do formulário.
    private const long MaxPedido = Arquivos.MaxBytes + 1024 * 1024;

    // Só o próprio sistema fornece scripts, fontes e conexões. O estilo "inline" é exigido pelo Angular.
    private const string Politica =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
        "font-src 'self' data:; connect-src 'self'; worker-src 'self' blob:; frame-src 'self'; object-src 'none'; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    public static void Adicionar(WebApplicationBuilder builder, string pastaDeDados)
    {
        var exigirHttps = builder.Configuration.GetValue("Seguranca:ExigirHttps", true);
        var limiteGeral = builder.Configuration.GetValue("Seguranca:LimiteGeralPorMinuto", 300);
        var limiteLogin = builder.Configuration.GetValue("Seguranca:LimiteLoginPorMinuto", 10);

        // Kestrel é o servidor web interno do ASP.NET. Atrás do IIS ele recebe os pedidos já repassados; o limite vale nos dois lugares.
        builder.WebHost.ConfigureKestrel(o => { o.AddServerHeader = false; o.Limits.MaxRequestBodySize = MaxPedido; });

        // Chaves que protegem o cookie: guardadas em pasta própria para a sessão sobreviver a reinícios.
        var chaves = builder.Services.AddDataProtection()
            .SetApplicationName("AMRH")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(pastaDeDados, "chaves")));
        // No Windows, as chaves ficam cifradas com o DPAPI da máquina: o arquivo copiado para outro computador não abre.
        if (OperatingSystem.IsWindows()) chaves.ProtectKeysWithDpapi(protectToLocalMachine: true);

        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "amrh";
            // HttpOnly: o JavaScript da página não lê o cookie. SameSite=Strict: o navegador só o envia em pedidos feitos a partir deste mesmo site.
            // Secure: só trafega por HTTPS (desligado apenas se Seguranca:ExigirHttps for false, para testes sem certificado).
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = exigirHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            o.ExpireTimeSpan = TimeSpan.FromHours(8);
            // API: responder 401/403 em vez de redirecionar para uma página de login.
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            // A cada pedido, confere no banco se o usuário continua ativo e se a sessão não foi encerrada.
            o.Events.OnValidatePrincipal = async c =>
            {
                var banco = c.HttpContext.RequestServices.GetRequiredService<IBanco>();
                if (int.TryParse(c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                    && await banco.UsuarioPorId(id) is { Ativo: true } usuario
                    && usuario.Selo.ToString() == c.Principal!.FindFirstValue("selo"))
                {
                    c.HttpContext.Items["usuario"] = usuario;
                    return;
                }
                c.RejectPrincipal();
                await c.HttpContext.SignOutAsync();
            };
        });
        builder.Services.AddAuthorization();

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (c, cancel) =>
            {
                c.HttpContext.Response.Headers.RetryAfter = "60";
                await c.HttpContext.Response.WriteAsJsonAsync(new { erro = "Muitas solicitações seguidas. Aguarde um minuto." }, cancel);
            };
            // Limite geral por usuário (ou por computador, antes do login).
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => Janela(
                ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? $"usuario:{id}" : $"ip:{Ip(ctx)}", limiteGeral));
            // Limite menor para login e troca de senha.
            o.AddPolicy("login", ctx => Janela($"login:{Ip(ctx)}", limiteLogin));
        });
    }

    /// <summary>Limite de pedidos em janela fixa de 1 minuto. Cada chave (usuário ou computador) tem a própria contagem.</summary>
    private static RateLimitPartition<string> Janela(string chave, int limite) => RateLimitPartition.GetFixedWindowLimiter(
        chave, _ => new FixedWindowRateLimiterOptions { PermitLimit = limite, Window = TimeSpan.FromMinutes(1) });

    /// <summary>Endereço do computador que fez o pedido, usado na auditoria e no limite de login.</summary>
    public static string Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "";

    /// <summary>Usuário logado neste pedido. OnValidatePrincipal já o buscou no banco e o deixou em HttpContext.Items.</summary>
    public static Usuario Atual(this HttpContext ctx) => (Usuario)ctx.Items["usuario"]!;

    public static void Usar(WebApplication app)
    {
        // Nenhum detalhe interno vai para a tela; o erro completo fica no log do servidor.
        app.UseExceptionHandler(e => e.Run(async ctx =>
        {
            var erro = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
            var (codigo, mensagem) = erro switch
            {
                DbException => (503, "O banco de dados não respondeu. Avise o suporte de TI."),
                BadHttpRequestException b => (b.StatusCode, "Pedido inválido ou grande demais."),
                _ => (500, "Erro inesperado. Tente novamente; se continuar, avise o suporte de TI.")
            };
            ctx.Response.StatusCode = codigo;
            await ctx.Response.WriteAsJsonAsync(new { erro = mensagem });
        }));

        app.Use((ctx, next) =>
        {
            var h = ctx.Response.Headers;
            // Cabeçalhos de defesa: nosniff impede o navegador de adivinhar o tipo do arquivo, X-Frame-Options e a política
            // de conteúdo (CSP) limitam quem pode embutir ou injetar scripts, e a API nunca é guardada em cache.
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "SAMEORIGIN";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
            else h.ContentSecurityPolicy = Politica;
            // Mesmo limite de tamanho no Kestrel e no IIS.
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } corpo) corpo.MaxRequestBodySize = MaxPedido;
            return next();
        });

        // HSTS manda o navegador usar sempre HTTPS neste endereço, e o redirecionamento leva quem digitou http:// para https://.
        if (app.Configuration.GetValue("Seguranca:ExigirHttps", true))
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        // Arquivos do Angular (wwwroot) e depois, na ordem: quem é o usuário, limite de pedidos, CSRF e permissão da rota.
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseRateLimiter();

        // Proteção contra pedidos forjados por outros sites (CSRF): além do cookie SameSite=Strict,
        // toda alteração exige um cabeçalho que outro site não consegue enviar sem permissão (CORS).
        app.Use(async (ctx, next) =>
        {
            var metodo = ctx.Request.Method;
            if (ctx.Request.Path.StartsWithSegments("/api")
                && !HttpMethods.IsGet(metodo) && !HttpMethods.IsHead(metodo) && !HttpMethods.IsOptions(metodo)
                && ctx.Request.Headers["X-AMRH"] != "1")
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { erro = "Pedido recusado por segurança." });
                return;
            }
            await next();
        });
        app.UseAuthorization();
    }
}
