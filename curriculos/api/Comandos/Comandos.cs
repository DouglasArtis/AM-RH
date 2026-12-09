using System.Data.Common;
using System.Text;

namespace Api;

/// <summary>Tarefas do suporte de TI, executadas pela linha de comando no próprio servidor.</summary>
public static class Comandos
{
    private const string PassoDoPerfil = "Criar um usuário com o perfil Recepcionista, ler e alterar";

    /// <summary>Cria o primeiro administrador, pedindo o login e a senha no terminal. Rodar uma vez, na instalação.</summary>
    public static async Task<int> CriarAdmin(IBanco banco)
    {
        Console.WriteLine("Criar (ou recuperar) um administrador do A.M RH.");
        Console.Write("Usuário (ex.: admin): ");
        var login = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
        if (!Conta.LoginValido(login)) return Falhou("Use de 3 a 50 caracteres: letras sem acento, números, ponto, hífen ou sublinhado.");

        var existente = await banco.UsuarioPorLogin(login);
        if (existente is not null)
        {
            Console.Write("Esse usuário já existe. Redefinir a senha e deixá-lo como administrador ativo? (s/N): ");
            if (!(Console.ReadLine() ?? "").Trim().Equals("s", StringComparison.OrdinalIgnoreCase)) return Falhou("Nada foi alterado.");
        }

        Console.Write("Nome que aparece na tela: ");
        var nome = (Console.ReadLine() ?? "").Trim();
        if (nome.Length is 0 or > 100) return Falhou("Informe o nome (até 100 caracteres).");

        Console.Write("Senha (mínimo de 10 caracteres; não aparece ao digitar): ");
        var senha = LerSenha();
        if (Conta.ProblemaNaSenha(senha, login) is { } problema) return Falhou(problema);
        Console.Write("Repita a senha: ");
        if (LerSenha() != senha) return Falhou("As senhas não são iguais.");

        var u = existente ?? new Usuario { Login = login };
        u.Nome = nome;
        u.Perfil = Conta.Admin;
        u.SenhaHash = Conta.Hash(senha);
        u.TrocarSenha = false;
        u.Ativo = true;
        u.FalhasLogin = 0;
        u.BloqueadoAte = null;
        u.Selo = Guid.NewGuid();
        if (existente is not null) await banco.SalvarUsuario(u);
        else if (await banco.CriarUsuario(u) is null) return Falhou("Esse usuário acabou de ser criado por outra pessoa.");
        await banco.Auditar(login, "admin-pela-linha-de-comando", Environment.UserName, "");
        Console.WriteLine($"Pronto. Entre no sistema com o usuário \"{login}\".");
        return 0;
    }

    /// <summary>
    /// Prova que o banco real funciona: cria dados temporários (marcados com "zz_verificacao_"), passa por cada operação
    /// (usuário, candidato, entrevista, arquivo, cargos, acentos) e apaga tudo no fim. Rodar depois de executar os scripts SQL.
    /// </summary>
    public static async Task<int> VerificarBanco(IBanco banco)
    {
        var marca = $"zz_verificacao_{Guid.NewGuid():N}"[..30];
        Usuario? usuario = null;
        Candidate? candidato = null;
        var passo = "";
        void Passo(string nome) { passo = nome; Console.WriteLine($"- {nome}"); }
        void Exigir(bool certo, string oQue) { if (!certo) throw new InvalidOperationException($"Resultado inesperado: {oQue}."); }

        try
        {
            Passo("Ler as listas de opções");
            var opcoes = await banco.Opcoes();
            Exigir(opcoes is { Motivos.Length: > 0, Escolaridades.Length: > 0, Origens.Length: > 0, Tipos.Length: > 0 },
                "há listas vazias; execute o script 03_dados_iniciais.sql");
            Exigir(opcoes.Cargos.Length > 0, "a lista de cargos está vazia; execute o script 07_cargos.sql");
            Exigir(opcoes.Motivos.Contains("Outro") && opcoes.Escolaridades.Contains("Médio completo"), "acentos ou itens das listas");

            Passo(PassoDoPerfil);
            usuario = await banco.CriarUsuario(new Usuario
            {
                Login = marca, Nome = "Verificação", Perfil = Conta.Recepcao, SenhaHash = Conta.Hash(Guid.NewGuid().ToString())
            });
            Exigir(usuario is not null, "usuário não criado");
            Exigir(await banco.CriarUsuario(new Usuario { Login = marca, Nome = "Repetido", SenhaHash = "x" }) is null, "login repetido foi aceito");
            await banco.RegistrarFalhaDeLogin(usuario!.Id, 2, DateTime.UtcNow.AddMinutes(1));
            await banco.RegistrarFalhaDeLogin(usuario.Id, 2, DateTime.UtcNow.AddMinutes(1));
            var lido = await banco.UsuarioPorId(usuario.Id);
            Exigir(lido?.BloqueadoAte > DateTime.UtcNow && lido.Nome == "Verificação", "bloqueio por tentativas");
            lido!.BloqueadoAte = null;
            lido.Ativo = false;
            await banco.SalvarUsuario(lido);
            Exigir((await banco.UsuarioPorLogin(marca)) is { Ativo: false, BloqueadoAte: null }, "alteração do usuário");
            Exigir((await banco.Usuarios()).Any(u => u.Id == usuario.Id), "lista de usuários");

            Passo("Cadastrar um candidato");
            var novo = new Candidate
            {
                Nome = marca, Telefone = "(00) 00000-0000", Cargos = [opcoes.Cargos[0]], Resumo = "Verificação de acentuação: ç ã é",
                Escolaridade = "Médio completo", Origem = opcoes.Origens[0], Recebido = Datas.Hoje
            };
            novo.Log("Verificação", "Cadastrou o candidato");
            candidato = await banco.CriarCandidato(novo);
            Exigir(candidato.Id > 0 && candidato.Resumo.EndsWith("ç ã é") && candidato.Cargos.SequenceEqual(new[] { opcoes.Cargos[0] }) && candidato.Historico.Count == 1, "cadastro do candidato");

            Passo("Anexar texto longo e agendar entrevista");
            var texto = new string('á', 40_000);
            var r = await banco.AlterarCandidato(candidato.Id, c =>
            {
                new StatusInput("Triagem", null, null, false, null).ApplyTo(c);
                c.Texto = texto; c.Arquivo = "teste.pdf"; c.ArquivoId = "teste.pdf";
                c.Entrevistas.Add(new Interview { Data = "2030-01-15T14:30", Tipo = opcoes.Tipos[0], Quem = "Verificação" });
                c.Log("Verificação", "Registrou entrevista");
                c.AdvanceAfterInterview("Verificação");
                return null;
            });
            candidato = r.Candidato!;
            Exigir(candidato.Texto == texto && candidato.Status == "Entrevista agendada"
                && candidato.Entrevistas is [{ Data: "2030-01-15T14:30" }] && candidato.Historico.Count == 3, "entrevista");

            Passo("Atualizar entrevista e registrar não admissão");
            r = await banco.AlterarCandidato(candidato.Id, c =>
            {
                c.Entrevistas[0].Resultado = "Não compareceu"; c.Entrevistas[0].Versao++; c.Entrevistas[0].Alterada = true;
                new StatusInput("Não admitido", "Outro", "Observação", false, null).ApplyTo(c);
                c.Versao++;
                return null;
            });
            Exigir(r.Candidato is { Motivo: "Outro", Versao: 2 } && r.Candidato.Entrevistas is [{ Resultado: "Não compareceu", Versao: 2 }], "não admissão");

            Passo("Guardar como possível candidato, com data de autorização");
            r = await banco.AlterarCandidato(candidato.Id, c => { new StatusInput("Possíveis candidatos", null, "", true, "2030-02-01").ApplyTo(c); return null; });
            Exigir(r.Candidato is { Motivo: "", AutorizouEm: "2030-02-01", RevisarEm: "2031-02-01" }, "autorização");

            Passo("Recusar uma alteração sem gravar nada");
            r = await banco.AlterarCandidato(candidato.Id, c => { c.Nome = "Não deve gravar"; return new Falha("recusada"); });
            Exigir(r.Falha is not null && (await banco.Candidato(candidato.Id))!.Nome == marca, "alteração recusada");
            Exigir((await banco.Candidatos(comHistorico: false)).Any(c => c.Id == candidato.Id && c.Historico.Count == 0), "lista de candidatos");

            Passo("Excluir o candidato");
            Exigir(await banco.ExcluirCandidato(candidato.Id) is not null && await banco.Candidato(candidato.Id) is null, "exclusão");
            candidato = null;

            Passo("Gravar no registro de segurança");
            await banco.Auditar(marca, "verificacao-do-banco", Environment.UserName, "");

            Console.WriteLine("Tudo certo: todas as operações funcionaram neste banco.");
            return 0;
        }
        catch (Exception e) when (e is DbException or InvalidOperationException)
        {
            var dica = passo == PassoDoPerfil ? "\nSe o banco já existia, execute o script banco/06_perfil_recepcionista.sql." : "";
            return Falhou($"Falhou em \"{passo}\": {e.Message}{dica}");
        }
        finally
        {
            try
            {
                if (candidato is not null) await banco.ExcluirCandidato(candidato.Id);
                if (usuario is not null) await banco.ExcluirUsuario(usuario.Id);
            }
            catch (DbException e) { Console.Error.WriteLine($"Não foi possível apagar os dados temporários ({marca}): {e.Message}"); }
        }
    }

    private static int Falhou(string mensagem)
    {
        Console.Error.WriteLine(mensagem);
        return 1;
    }

    private static string LerSenha()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var senha = new StringBuilder();
        while (Console.ReadKey(intercept: true) is var tecla && tecla.Key != ConsoleKey.Enter)
        {
            if (tecla.Key == ConsoleKey.Backspace) { if (senha.Length > 0) senha.Length--; }
            else if (!char.IsControl(tecla.KeyChar)) senha.Append(tecla.KeyChar);
        }
        Console.WriteLine();
        return senha.ToString();
    }
}
