// Partida da API do A.M RH. Não há classe Program nem Main: são "top-level statements", e o C# monta o Main sozinho.
// Ordem do arquivo: ler a conexão, tratar os comandos de suporte (criar-admin, verificar-banco), registrar os serviços,
// montar a segurança, declarar as rotas e ligar o servidor.
using System.Data.Common;
using Api;

var builder = WebApplication.CreateBuilder(args);

// "is { Length: > 0 } texto" confere que o valor existe e não é vazio, e já o guarda na variável "texto".
var conexao = builder.Configuration.GetConnectionString("AMRH") is { Length: > 0 } texto
    ? texto
    : throw new InvalidOperationException("Defina ConnectionStrings:AMRH no appsettings.json.");
var banco = BancoPadrao.Criar(conexao);

// ---------- Comandos do suporte de TI ----------
// Rodados pela linha de comando no servidor (dotnet Api.dll criar-admin). Executam e encerram sem abrir o site.
if (args.FirstOrDefault(a => a is "criar-admin" or "verificar-banco") is { } comando)
{
    try
    {
        return comando == "criar-admin" ? await Comandos.CriarAdmin(banco) : await Comandos.VerificarBanco(banco);
    }
    catch (DbException e)
    {
        Console.Error.WriteLine($"Não consegui acessar o banco: {e.Message}");
        Console.Error.WriteLine("Confira se o serviço do SQL Server está em execução, se os scripts da pasta banco foram executados e a conexão no appsettings.json.");
        return 1;
    }
}

// Currículos, chaves do cookie e outros arquivos ficam nesta pasta, fora do site publicado. Em produção, aponte Dados:Pasta
// para um caminho que sobreviva à troca de versão do site (por exemplo D:\AMRH\dados) e que entre no backup.
var pastaDeDados = builder.Configuration["Dados:Pasta"] is { Length: > 0 } pasta
    ? pasta
    : Path.Combine(builder.Environment.ContentRootPath, "App_Data");

// Singleton: uma única instância serve a aplicação inteira. O banco abre uma conexão nova a cada operação, então nenhuma conexão é compartilhada.
builder.Services.AddSingleton(banco);
builder.Services.AddSingleton(new Arquivos(pastaDeDados));
Seguranca.Adicionar(builder, pastaDeDados);

var app = builder.Build();
Seguranca.Usar(app);

// Cada alteração bem-sucedida muda o número que o pulso devolve; as telas abertas então recarregam as listas.
app.Use(async (ctx, next) => { await next(); if (Pulso.Altera(ctx)) Pulso.Mudou(); });

// Todas as rotas da API exigem login. "liberada" também exige que a senha temporária já tenha sido trocada.
// MapGroup agrupa rotas com o mesmo prefixo e as mesmas regras. "conta" serve login e troca de senha; "liberada" serve o resto.
var conta = app.MapGroup("/api").RequireAuthorization();
var liberada = conta.MapGroup("").AddEndpointFilter(async (contexto, proximo) =>
    contexto.HttpContext.Atual().TrocarSenha
        ? Results.Json(new { erro = "Troque a senha temporária para continuar.", trocarSenha = true }, statusCode: 403)
        : await proximo(contexto));

Conta.Mapear(app, conta, liberada);
Pulso.Mapear(liberada);
Candidatos.Mapear(liberada);

// Rota inexistente em /api responde 404 em JSON. Qualquer outro endereço devolve o index.html, e o Angular decide a tela.
app.Map("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

// Avisa no log, logo na partida, o que falta para usar o sistema.
try
{
    if ((await banco.Usuarios()).Count == 0)
        app.Logger.LogWarning("Não há usuários. Crie o primeiro administrador com o comando: criar-admin");
}
catch (DbException e)
{
    app.Logger.LogError(e, "Sem acesso ao banco de dados. Confira o SQL Server, os scripts e a conexão no appsettings.json.");
}

app.Run();
return 0;
