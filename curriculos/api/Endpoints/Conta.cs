using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Api;

public record LoginInput(string? Usuario, string? Senha);
public record SenhaInput(string? Atual, string? Nova);
public record NovoUsuarioInput(string? Login, string? Nome, string? Perfil);
public record UsuarioInput(string? Nome, string? Perfil, bool Ativo);

/// <summary>Login, troca de senha e cadastro de usuários.</summary>
public static partial class Conta
{
    public const string Admin = "Administrador";
    public const string Rh = "RH";
    public const string Recepcao = "Recepcionista";
    public static readonly string[] Perfis = [Admin, Rh, Recepcao];
    /// <summary>Acesso a todo o processo. Qualquer outro perfil recebe só o acesso da recepção.</summary>
    public static bool Completo(this Usuario u) => u.Perfil is Admin or Rh;
    // Bloqueio por tentativas: 5 senhas erradas seguidas bloqueiam o login por 15 minutos (o administrador também pode liberar).
    private const int TentativasAteBloquear = 5;
    private const int MinutosDeBloqueio = 15;
    // A mesma resposta para qualquer falha: não revela se o usuário existe.
    private const string Recusa = "Usuário ou senha incorretos. Depois de 5 erros, o acesso fica bloqueado por 15 minutos.";

    // O PasswordHasher do ASP.NET Identity gera hash com sal e custo alto; o hash muda a cada geração e nunca volta a ser senha.
    // HashDeComparacao existe para gastar o mesmo tempo quando o usuário não existe (veja o login).
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string HashDeComparacao = Hash(Guid.NewGuid().ToString());

    public static string Hash(string senha) => Hasher.HashPassword("", senha);
    private static bool Confere(string hash, string senha) =>
        Hasher.VerifyHashedPassword("", hash, senha) != PasswordVerificationResult.Failed;

    // Login: de 3 a 50 caracteres, só letras minúsculas sem acento, números, ponto, sublinhado e hífen. [GeneratedRegex] compila a regra junto com o programa.
    [GeneratedRegex("^[a-z0-9._-]{3,50}$")]
    private static partial Regex FormatoDoLogin();
    public static bool LoginValido(string login) => FormatoDoLogin().IsMatch(login);

    /// <summary>Regras da senha nova. Devolve a mensagem do primeiro problema ou null se está boa.</summary>
    public static string? ProblemaNaSenha(string senha, string login) =>
        senha.Length < 10 ? "A senha precisa ter pelo menos 10 caracteres."
        : senha.Length > 128 ? "A senha pode ter no máximo 128 caracteres."
        : senha.Distinct().Count() < 5 ? "Escolha uma senha menos repetitiva."
        : senha.Contains(login, StringComparison.OrdinalIgnoreCase) ? "A senha não pode conter o nome de usuário."
        : null;

    /// <summary>Senha temporária de 14 caracteres sem letras parecidas (0/O, 1/l/I), para ser lida e digitada sem erro. O usuário troca no primeiro acesso.</summary>
    private static string SenhaTemporaria() =>
        RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyzABCDEFGHJKMNPQRSTUVWXYZ23456789", 14);

    private static object Perfil(Usuario u) => new { login = u.Login, nome = u.Nome, perfil = u.Perfil, trocarSenha = u.TrocarSenha };

    private static object Linha(Usuario u) => new
    {
        id = u.Id, login = u.Login, nome = u.Nome, perfil = u.Perfil, ativo = u.Ativo,
        trocarSenha = u.TrocarSenha, bloqueado = u.BloqueadoAte > DateTime.UtcNow
    };

    /// <summary>Cria o cookie de login. Os "claims" são as informações guardadas nele: id, nome, perfil e o selo da sessão.</summary>
    private static Task Entrar(HttpContext ctx, Usuario u) => ctx.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()), new Claim(ClaimTypes.Name, u.Nome),
            new Claim(ClaimTypes.Role, u.Perfil), new Claim("selo", u.Selo.ToString())
        ],
        CookieAuthenticationDefaults.AuthenticationScheme)));

    private static Task Auditar(IBanco banco, HttpContext ctx, string login, string acao, string detalhe = "") =>
        banco.Auditar(login, acao, detalhe, Seguranca.Ip(ctx));

    /// <summary>Resposta de erro padrão: JSON { erro: "mensagem" } com o código HTTP. A tela mostra a mensagem.</summary>
    public static IResult Erro(string mensagem, int codigo = 400) => Results.Json(new { erro = mensagem }, statusCode: codigo);

    /// <param name="conta">Rotas liberadas mesmo com senha temporária.</param>
    /// <param name="liberada">Rotas que exigem a senha definitiva.</param>
    public static void Mapear(WebApplication app, RouteGroupBuilder conta, RouteGroupBuilder liberada)
    {
        app.MapPost("/api/login", async (LoginInput input, IBanco banco, HttpContext ctx) =>
        {
            var login = (input.Usuario ?? "").Trim().ToLowerInvariant();
            var senha = input.Senha ?? "";
            if (!LoginValido(login) || senha.Length > 128) return Erro(Recusa);

            var u = await banco.UsuarioPorLogin(login);
            var bloqueado = u?.BloqueadoAte > DateTime.UtcNow;
            // Confere sempre, para a resposta demorar o mesmo tempo exista o usuário ou não.
            var confere = Confere(u?.SenhaHash ?? HashDeComparacao, senha);
            if (u is null || !u.Ativo || bloqueado || !confere)
            {
                if (u is { Ativo: true } && !bloqueado)
                    await banco.RegistrarFalhaDeLogin(u.Id, TentativasAteBloquear, DateTime.UtcNow.AddMinutes(MinutosDeBloqueio));
                // Texto digitado por quem não existe não vai para o registro: pode ser uma senha no campo errado.
                await Auditar(banco, ctx, u?.Login ?? "(desconhecido)", "login-recusado", bloqueado ? "bloqueado" : "");
                return Erro(Recusa);
            }
            // Só regrava se houver contagem a zerar: não desfaz uma alteração feita pelo administrador neste instante.
            if (u.FalhasLogin > 0 || u.BloqueadoAte is not null)
            {
                u.FalhasLogin = 0;
                u.BloqueadoAte = null;
                await banco.SalvarUsuario(u);
            }
            await Entrar(ctx, u);
            await Auditar(banco, ctx, u.Login, "login");
            return Results.Ok(Perfil(u));
        }).RequireRateLimiting("login");

        // Quem sou eu: a tela chama ao abrir para saber se há sessão válida, o perfil e se precisa trocar a senha.
        conta.MapGet("/me", (HttpContext ctx) => Perfil(ctx.Atual()));

        conta.MapPost("/logout", async (IBanco banco, HttpContext ctx) =>
        {
            var u = ctx.Atual();
            u.Selo = Guid.NewGuid(); // um cookie copiado deixa de valer
            await banco.SalvarUsuario(u);
            Pulso.Sair(u.Login);
            await ctx.SignOutAsync();
            return Results.NoContent();
        });

        // Troca da própria senha (obrigatória no primeiro acesso). Exige a senha atual, aplica as regras e encerra as outras sessões.
        conta.MapPost("/password", async (SenhaInput input, IBanco banco, HttpContext ctx) =>
        {
            var u = ctx.Atual();
            var nova = input.Nova ?? "";
            if ((input.Atual ?? "").Length > 128 || !Confere(u.SenhaHash, input.Atual ?? "")) return Erro("A senha atual não confere.");
            if (ProblemaNaSenha(nova, u.Login) is { } problema) return Erro(problema);
            if (nova == input.Atual) return Erro("A nova senha precisa ser diferente da atual.");
            u.SenhaHash = Hash(nova);
            u.TrocarSenha = false;
            u.Selo = Guid.NewGuid();
            await banco.SalvarUsuario(u);
            await Entrar(ctx, u);
            await Auditar(banco, ctx, u.Login, "senha-trocada");
            return Results.Ok(Perfil(u));
        }).RequireRateLimiting("login");

        // Administração de usuários: só o Administrador. Usuário não é excluído, é desativado, para o histórico continuar com o nome.
        var usuarios = liberada.MapGroup("/users").RequireAuthorization(p => p.RequireRole(Admin));

        usuarios.MapGet("", async (IBanco banco) => (await banco.Usuarios()).Select(Linha));

        usuarios.MapPost("", async (NovoUsuarioInput input, IBanco banco, HttpContext ctx) =>
        {
            var login = (input.Login ?? "").Trim().ToLowerInvariant();
            var nome = (input.Nome ?? "").Trim();
            if (!LoginValido(login)) return Erro("O usuário deve ter de 3 a 50 caracteres: letras sem acento, números, ponto, hífen ou sublinhado.");
            if (nome.Length is 0 or > 100) return Erro("Informe o nome (até 100 caracteres).");
            if (!Perfis.Contains(input.Perfil)) return Erro("Perfil inválido.");
            var senha = SenhaTemporaria();
            var novo = await banco.CriarUsuario(new Usuario { Login = login, Nome = nome, Perfil = input.Perfil!, SenhaHash = Hash(senha) });
            if (novo is null) return Erro("Já existe um usuário com esse login.");
            await Auditar(banco, ctx, ctx.Atual().Login, "usuario-criado", $"{login} ({novo.Perfil})");
            return Results.Ok(new { usuario = Linha(novo), senhaTemporaria = senha });
        });

        usuarios.MapPut("/{id:int}", async (int id, UsuarioInput input, IBanco banco, HttpContext ctx) =>
        {
            var u = await banco.UsuarioPorId(id);
            if (u is null) return Erro("Usuário não encontrado.", 404);
            var nome = (input.Nome ?? "").Trim();
            if (nome.Length is 0 or > 100) return Erro("Informe o nome (até 100 caracteres).");
            if (!Perfis.Contains(input.Perfil)) return Erro("Perfil inválido.");
            var mudouAcesso = u.Perfil != input.Perfil || u.Ativo != input.Ativo;
            // Impede o administrador de se trancar para fora.
            if (u.Id == ctx.Atual().Id && mudouAcesso) return Erro("Você não pode alterar o próprio perfil nem se desativar.");
            u.Nome = nome;
            u.Perfil = input.Perfil!;
            u.Ativo = input.Ativo;
            if (mudouAcesso) u.Selo = Guid.NewGuid(); // encerra as sessões abertas
            await banco.SalvarUsuario(u);
            await Auditar(banco, ctx, ctx.Atual().Login, "usuario-alterado", $"{u.Login}: {u.Perfil}, {(u.Ativo ? "ativo" : "desativado")}");
            return Results.Ok(Linha(u));
        });

        // Gera uma nova senha temporária (esqueci a senha). A pessoa troca no próximo acesso.
        usuarios.MapPost("/{id:int}/password", async (int id, IBanco banco, HttpContext ctx) =>
        {
            var u = await banco.UsuarioPorId(id);
            if (u is null) return Erro("Usuário não encontrado.", 404);
            if (u.Id == ctx.Atual().Id) return Erro("Para a sua própria senha, use Trocar senha.");
            var senha = SenhaTemporaria();
            u.SenhaHash = Hash(senha);
            u.TrocarSenha = true;
            u.FalhasLogin = 0;
            u.BloqueadoAte = null;
            u.Selo = Guid.NewGuid();
            await banco.SalvarUsuario(u);
            await Auditar(banco, ctx, ctx.Atual().Login, "senha-redefinida", u.Login);
            return Results.Ok(new { usuario = Linha(u), senhaTemporaria = senha });
        });
    }
}
