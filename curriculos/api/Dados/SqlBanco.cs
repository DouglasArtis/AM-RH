using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Api;

public static class BancoPadrao
{
    public static IBanco Criar(string conexao) => new SqlBanco(conexao);
}

/// <summary>
/// Acesso ao SQL Server com ADO.NET. Todos os valores vão como parâmetros: nenhum texto
/// vindo da tela é juntado ao comando SQL.
/// </summary>
public sealed class SqlBanco(string conexao) : IBanco
{
    // Formatos de data trocados com a tela: o banco guarda DATE/DATETIME2 e a tela recebe texto.
    private const string Dia = "yyyy-MM-dd";
    private const string Minuto = "yyyy-MM-ddTHH:mm";

    // ---------- Listas ----------
    public async Task<Opcoes> Opcoes()
    {
        await using var c = await Abrir();
        async Task<string[]> Lista(string sql) => [.. await Ler(c, null, sql, r => r.GetString(0))];
        return new Opcoes(
            Listas.Situacoes,
            await Lista("SELECT Nome FROM dbo.MotivosNaoAdmissao ORDER BY Ordem, Nome"),
            await Lista("SELECT Nome FROM dbo.Escolaridades ORDER BY Ordem, Nome"),
            await Lista("SELECT Nome FROM dbo.Origens ORDER BY Ordem, Nome"),
            await Lista("SELECT Nome FROM dbo.TiposEntrevista ORDER BY Ordem, Nome"),
            Listas.Resultados,
            await Lista("SELECT Nome FROM dbo.Cargos WHERE Ativo = 1 ORDER BY Ordem, Nome"));
    }

    // ---------- Usuários ----------
    private const string SelectUsuarios =
        "SELECT Id, Login, Nome, Perfil, SenhaHash, TrocarSenha, Ativo, FalhasLogin, BloqueadoAte, Selo FROM dbo.Usuarios";

    private static Usuario LerUsuario(DbDataReader r) => new()
    {
        Id = (int)r["Id"], Login = (string)r["Login"], Nome = (string)r["Nome"], Perfil = (string)r["Perfil"],
        SenhaHash = (string)r["SenhaHash"], TrocarSenha = (bool)r["TrocarSenha"], Ativo = (bool)r["Ativo"],
        FalhasLogin = (int)r["FalhasLogin"], BloqueadoAte = r["BloqueadoAte"] as DateTime?, Selo = (Guid)r["Selo"]
    };

    public async Task<Usuario?> UsuarioPorId(int id)
    {
        await using var c = await Abrir();
        return (await Ler(c, null, $"{SelectUsuarios} WHERE Id = @id", LerUsuario, ("id", id))).FirstOrDefault();
    }

    public async Task<Usuario?> UsuarioPorLogin(string login)
    {
        await using var c = await Abrir();
        return (await Ler(c, null, $"{SelectUsuarios} WHERE Login = @login", LerUsuario, ("login", login))).FirstOrDefault();
    }

    public async Task<List<Usuario>> Usuarios()
    {
        await using var c = await Abrir();
        return await Ler(c, null, $"{SelectUsuarios} ORDER BY Nome", LerUsuario);
    }

    public async Task<Usuario?> CriarUsuario(Usuario u)
    {
        await using var c = await Abrir();
        await using var cmd = Comando(c, null, """
            INSERT INTO dbo.Usuarios (Login, Nome, Perfil, SenhaHash, TrocarSenha, Ativo, Selo)
            OUTPUT INSERTED.Id
            SELECT @login, @nome, @perfil, @hash, @trocar, @ativo, @selo
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Usuarios WITH (UPDLOCK, HOLDLOCK) WHERE Login = @login)
            """,
            ("login", u.Login), ("nome", u.Nome), ("perfil", u.Perfil), ("hash", u.SenhaHash),
            ("trocar", u.TrocarSenha), ("ativo", u.Ativo), ("selo", u.Selo));
        if (await cmd.ExecuteScalarAsync() is not int id) return null;
        u.Id = id;
        return u;
    }

    public async Task SalvarUsuario(Usuario u)
    {
        await using var c = await Abrir();
        await Executar(c, null, """
            UPDATE dbo.Usuarios
            SET Nome = @nome, Perfil = @perfil, SenhaHash = @hash, TrocarSenha = @trocar, Ativo = @ativo,
                FalhasLogin = @falhas, BloqueadoAte = @bloqueado, Selo = @selo
            WHERE Id = @id
            """,
            ("id", u.Id), ("nome", u.Nome), ("perfil", u.Perfil), ("hash", u.SenhaHash), ("trocar", u.TrocarSenha),
            ("ativo", u.Ativo), ("falhas", u.FalhasLogin), ("bloqueado", u.BloqueadoAte), ("selo", u.Selo));
    }

    public async Task RegistrarFalhaDeLogin(int id, int limite, DateTime bloquearAte)
    {
        await using var c = await Abrir();
        // Uma única instrução: tentativas simultâneas não perdem a contagem.
        await Executar(c, null, """
            UPDATE dbo.Usuarios
            SET FalhasLogin  = CASE WHEN FalhasLogin + 1 >= @limite THEN 0 ELSE FalhasLogin + 1 END,
                BloqueadoAte = CASE WHEN FalhasLogin + 1 >= @limite THEN @ate ELSE BloqueadoAte END
            WHERE Id = @id
            """, ("id", id), ("limite", limite), ("ate", bloquearAte));
    }

    public async Task ExcluirUsuario(int id)
    {
        await using var c = await Abrir();
        await Executar(c, null, "DELETE FROM dbo.Usuarios WHERE Id = @id", ("id", id));
    }

    // ---------- Candidatos ----------
    public async Task<List<Candidate>> Candidatos(bool comHistorico)
    {
        await using var c = await Abrir();
        return await Carregar(c, null, null, comHistorico);
    }

    public async Task<Candidate?> Candidato(int id)
    {
        await using var c = await Abrir();
        return (await Carregar(c, null, id, true)).FirstOrDefault();
    }

    /// <summary>
    /// Lê candidatos (todos, ou um pelo id) com cargos, entrevistas e, se pedido, o histórico. São quatro consultas, uma por
    /// assunto, ligadas por um dicionário de Id para candidato: evita repetir o candidato em cada linha de um JOIN gigante.
    /// shortcut: traz tudo, inclusive o texto dos currículos; passando de ~1.000 candidatos, buscar e paginar no servidor.
    /// </summary>
    private static async Task<List<Candidate>> Carregar(DbConnection c, DbTransaction? t, int? id, bool comHistorico)
    {
        (string, object?)[] p = id is null ? [] : [("id", id)];
        // Dentro de uma transação, o UPDLOCK faz a segunda alteração do mesmo candidato esperar a primeira.
        var trava = t is null ? "" : "WITH (UPDLOCK, ROWLOCK)";

        var lista = await Ler(c, t, $"""
            SELECT c.Id, c.Nome, c.Telefone, c.Email, c.Cidade, c.CargoAntigo, esc.Nome AS Escolaridade, c.Resumo,
                   c.PalavrasChave, c.RecebidoEm, ori.Nome AS Origem, c.PretensaoSalarial, c.Disponibilidade,
                   c.ArquivoNome, c.ArquivoId, c.ArquivoTexto, c.Situacao, c.SituacaoDesde, mot.Nome AS Motivo,
                   c.Observacao, c.Autorizou, c.AutorizouEm, c.Versao
            FROM dbo.Candidatos AS c {trava}
            JOIN dbo.Escolaridades AS esc ON esc.Id = c.EscolaridadeId
            JOIN dbo.Origens AS ori ON ori.Id = c.OrigemId
            LEFT JOIN dbo.MotivosNaoAdmissao AS mot ON mot.Id = c.MotivoId
            {(id is null ? "" : "WHERE c.Id = @id")}
            ORDER BY c.Id DESC
            """,
            r => new Candidate
            {
                Id = (int)r["Id"], Nome = Texto(r, "Nome"), Telefone = Texto(r, "Telefone"), Email = Texto(r, "Email"),
                Cidade = Texto(r, "Cidade"), CargoAntigo = Texto(r, "CargoAntigo"), Escolaridade = Texto(r, "Escolaridade"),
                Resumo = Texto(r, "Resumo"), Palavras = Texto(r, "PalavrasChave"), Recebido = Data(r, "RecebidoEm", Dia),
                Origem = Texto(r, "Origem"), Salario = Texto(r, "PretensaoSalarial"), Disponibilidade = Texto(r, "Disponibilidade"),
                Arquivo = Texto(r, "ArquivoNome"), ArquivoId = Texto(r, "ArquivoId"), Texto = Texto(r, "ArquivoTexto"),
                Status = Texto(r, "Situacao"), Desde = Data(r, "SituacaoDesde", Dia), Motivo = Texto(r, "Motivo"),
                Obs = Texto(r, "Observacao"), Autorizou = (bool)r["Autorizou"], AutorizouEm = Data(r, "AutorizouEm", Dia),
                Versao = (int)r["Versao"]
            }, p);

        var porId = lista.ToDictionary(x => x.Id);

        foreach (var (dono, cargo) in await Ler(c, t, $"""
            SELECT cc.CandidatoId, g.Nome
            FROM dbo.CandidatoCargos AS cc
            JOIN dbo.Cargos AS g ON g.Id = cc.CargoId
            {(id is null ? "" : "WHERE cc.CandidatoId = @id")}
            ORDER BY g.Ordem, g.Nome
            """,
            r => ((int)r["CandidatoId"], (string)r["Nome"]), p))
            if (porId.TryGetValue(dono, out var candidato)) candidato.Cargos.Add(cargo);

        foreach (var (dono, entrevista) in await Ler(c, t, $"""
            SELECT e.CandidatoId, e.Id, e.DataHora, tp.Nome AS Tipo, e.Entrevistador, e.Resultado, e.Observacao, e.Versao
            FROM dbo.Entrevistas AS e
            JOIN dbo.TiposEntrevista AS tp ON tp.Id = e.TipoId
            {(id is null ? "" : "WHERE e.CandidatoId = @id")}
            ORDER BY e.DataHora, e.Id
            """,
            r => ((int)r["CandidatoId"], new Interview
            {
                Id = (int)r["Id"], Data = Data(r, "DataHora", Minuto), Tipo = Texto(r, "Tipo"), Quem = Texto(r, "Entrevistador"),
                Resultado = Texto(r, "Resultado"), Obs = Texto(r, "Observacao"), Versao = (int)r["Versao"]
            }), p))
            if (porId.TryGetValue(dono, out var candidato)) candidato.Entrevistas.Add(entrevista);

        if (comHistorico)
            foreach (var (dono, evento) in await Ler(c, t, $"""
                SELECT h.CandidatoId, h.Quando, h.Usuario, h.Texto
                FROM dbo.Historico AS h
                {(id is null ? "" : "WHERE h.CandidatoId = @id")}
                ORDER BY h.Id DESC
                """,
                r => ((int)r["CandidatoId"], new Event(Data(r, "Quando", Minuto), Texto(r, "Usuario"), Texto(r, "Texto"))), p))
                if (porId.TryGetValue(dono, out var candidato)) candidato.Historico.Add(evento);

        return lista;
    }

    /// <summary>Insere o candidato, os cargos marcados e o histórico na mesma transação: ou grava tudo, ou nada.</summary>
    public async Task<Candidate> CriarCandidato(Candidate novo)
    {
        await using var c = await Abrir();
        await using var t = await c.BeginTransactionAsync();
        await using (var cmd = Comando(c, t, """
            INSERT INTO dbo.Candidatos
                (Nome, Telefone, Email, Cidade, EscolaridadeId, Resumo, PalavrasChave, RecebidoEm, OrigemId,
                 PretensaoSalarial, Disponibilidade, Situacao, SituacaoDesde)
            OUTPUT INSERTED.Id
            VALUES
                (@nome, @telefone, @email, @cidade,
                 (SELECT Id FROM dbo.Escolaridades WHERE Nome = @escolaridade), @resumo, @palavras, @recebido,
                 (SELECT Id FROM dbo.Origens WHERE Nome = @origem), @salario, @disponibilidade, @situacao, @desde)
            """,
            ("nome", novo.Nome), ("telefone", novo.Telefone), ("email", novo.Email), ("cidade", novo.Cidade),
            ("escolaridade", novo.Escolaridade), ("resumo", novo.Resumo), ("palavras", novo.Palavras),
            ("recebido", ParaData(novo.Recebido, Dia)), ("origem", novo.Origem), ("salario", novo.Salario),
            ("disponibilidade", novo.Disponibilidade), ("situacao", novo.Status), ("desde", ParaData(novo.Desde, Dia))))
            novo.Id = (int)(await cmd.ExecuteScalarAsync())!;
        await GravarCargos(c, t, novo);
        await GravarHistorico(c, t, novo);
        await t.CommitAsync();
        return (await Carregar(c, null, novo.Id, true)).Single();
    }

    /// <summary>
    /// Lê o candidato com trava (UPDLOCK), deixa a regra de negócio mudar o objeto e regrava tudo em uma transação.
    /// Se a regra devolver uma Falha, a transação é descartada sem Commit e nada vai para o banco.
    /// CargoAntigo é zerado assim que há ao menos um cargo marcado, porque o texto antigo já cumpriu seu papel.
    /// </summary>
    public async Task<Alteracao> AlterarCandidato(int id, Func<Candidate, Falha?> mudar)
    {
        await using var c = await Abrir();
        await using (var t = await c.BeginTransactionAsync())
        {
            var atual = (await Carregar(c, t, id, false)).FirstOrDefault();
            if (atual is null) return new Alteracao(null, null);
            if (mudar(atual) is { } falha) return new Alteracao(null, falha); // sem Commit: nada é gravado

            await Executar(c, t, """
                UPDATE dbo.Candidatos
                SET Nome = @nome, Telefone = @telefone, Email = @email, Cidade = @cidade,
                    CargoAntigo = CASE WHEN @temCargos = 1 THEN N'' ELSE CargoAntigo END,
                    EscolaridadeId = (SELECT Id FROM dbo.Escolaridades WHERE Nome = @escolaridade),
                    Resumo = @resumo, PalavrasChave = @palavras, RecebidoEm = @recebido,
                    OrigemId = (SELECT Id FROM dbo.Origens WHERE Nome = @origem),
                    PretensaoSalarial = @salario, Disponibilidade = @disponibilidade,
                    ArquivoNome = @arquivo, ArquivoId = @arquivoId, ArquivoTexto = @texto,
                    Situacao = @situacao, SituacaoDesde = @desde,
                    MotivoId = (SELECT Id FROM dbo.MotivosNaoAdmissao WHERE Nome = @motivo),
                    Observacao = @obs, Autorizou = @autorizou, AutorizouEm = @autorizouEm,
                    Versao = @versao, AtualizadoEm = SYSDATETIME()
                WHERE Id = @id
                """,
                ("id", id), ("nome", atual.Nome), ("telefone", atual.Telefone), ("email", atual.Email), ("cidade", atual.Cidade),
                ("temCargos", atual.Cargos.Count > 0), ("escolaridade", atual.Escolaridade), ("resumo", atual.Resumo), ("palavras", atual.Palavras),
                ("recebido", ParaData(atual.Recebido, Dia)), ("origem", atual.Origem), ("salario", atual.Salario),
                ("disponibilidade", atual.Disponibilidade), ("arquivo", atual.Arquivo), ("arquivoId", atual.ArquivoId),
                ("texto", atual.Texto), ("situacao", atual.Status), ("desde", ParaData(atual.Desde, Dia)), ("motivo", atual.Motivo),
                ("obs", atual.Obs), ("autorizou", atual.Autorizou), ("autorizouEm", ParaData(atual.AutorizouEm, Dia)),
                ("versao", atual.Versao));

            await GravarCargos(c, t, atual);

            foreach (var e in atual.Entrevistas.Where(e => e.Id == 0 || e.Alterada))
            {
                (string, object?)[] p =
                [
                    ("candidato", id), ("data", ParaData(e.Data, Minuto)), ("tipo", e.Tipo), ("quem", e.Quem),
                    ("resultado", e.Resultado), ("obs", e.Obs), ("versao", e.Versao)
                ];
                if (e.Id != 0) p = [.. p, ("id", e.Id)];
                await Executar(c, t, e.Id == 0
                    ? """
                      INSERT INTO dbo.Entrevistas (CandidatoId, DataHora, TipoId, Entrevistador, Resultado, Observacao, Versao)
                      VALUES (@candidato, @data, (SELECT Id FROM dbo.TiposEntrevista WHERE Nome = @tipo), @quem, @resultado, @obs, @versao)
                      """
                    : """
                      UPDATE dbo.Entrevistas
                      SET DataHora = @data, TipoId = (SELECT Id FROM dbo.TiposEntrevista WHERE Nome = @tipo),
                          Entrevistador = @quem, Resultado = @resultado, Observacao = @obs, Versao = @versao
                      WHERE Id = @id AND CandidatoId = @candidato
                      """, p);
            }

            await GravarHistorico(c, t, atual);
            await t.CommitAsync();
        }
        return new Alteracao((await Carregar(c, null, id, true)).FirstOrDefault(), null);
    }

    /// <summary>Regrava as caixinhas do candidato: apaga as atuais e grava as marcadas (nomes que não existem na tabela Cargos são ignorados).</summary>
    private static async Task GravarCargos(DbConnection c, DbTransaction t, Candidate candidato)
    {
        await Executar(c, t, "DELETE FROM dbo.CandidatoCargos WHERE CandidatoId = @candidato", ("candidato", candidato.Id));
        foreach (var nome in candidato.Cargos.Distinct())
            await Executar(c, t, "INSERT INTO dbo.CandidatoCargos (CandidatoId, CargoId) SELECT @candidato, Id FROM dbo.Cargos WHERE Nome = @nome",
                ("candidato", candidato.Id), ("nome", nome));
    }

    private static async Task GravarHistorico(DbConnection c, DbTransaction t, Candidate candidato)
    {
        // A lista está da mais nova para a mais antiga; o banco recebe na ordem em que aconteceu.
        foreach (var h in candidato.Historico.Where(h => h.Novo).Reverse())
            await Executar(c, t, "INSERT INTO dbo.Historico (CandidatoId, Quando, Usuario, Texto) VALUES (@candidato, @quando, @usuario, @texto)",
                ("candidato", candidato.Id), ("quando", ParaData(h.Quando, Minuto)), ("usuario", h.Quem), ("texto", h.Texto));
    }

    public async Task<Candidate?> ExcluirCandidato(int id)
    {
        await using var c = await Abrir();
        await using var t = await c.BeginTransactionAsync();
        var atual = (await Carregar(c, t, id, false)).FirstOrDefault();
        if (atual is null) return null;
        // Entrevistas e histórico saem junto (ON DELETE CASCADE).
        await Executar(c, t, "DELETE FROM dbo.Candidatos WHERE Id = @id", ("id", id));
        await t.CommitAsync();
        return atual;
    }

    public async Task Auditar(string login, string acao, string detalhe, string ip)
    {
        await using var c = await Abrir();
        await Executar(c, null, "INSERT INTO dbo.Auditoria (Login, Acao, Detalhe, Ip) VALUES (@login, @acao, @detalhe, @ip)",
            ("login", login), ("acao", acao), ("detalhe", detalhe), ("ip", ip));
    }

    // ---------- Apoio ----------
    private async Task<DbConnection> Abrir()
    {
        DbConnection c = new SqlConnection(conexao);
        try { await c.OpenAsync(); return c; }
        catch { await c.DisposeAsync(); throw; }
    }

    private static DbCommand Comando(DbConnection c, DbTransaction? t, string sql, params (string Nome, object? Valor)[] parametros)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = t;
        cmd.CommandText = sql;
        foreach (var (nome, valor) in parametros)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@" + nome;
            if (valor is string s) { p.DbType = DbType.String; p.Size = s.Length > 4000 ? -1 : 4000; }
            else if (valor is DateTime) p.DbType = DbType.DateTime2;
            p.Value = valor ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }

    private static async Task Executar(DbConnection c, DbTransaction? t, string sql, params (string, object?)[] parametros)
    {
        await using var cmd = Comando(c, t, sql, parametros);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<T>> Ler<T>(DbConnection c, DbTransaction? t, string sql, Func<DbDataReader, T> linha, params (string, object?)[] parametros)
    {
        await using var cmd = Comando(c, t, sql, parametros);
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<T>();
        while (await r.ReadAsync()) lista.Add(linha(r));
        return lista;
    }

    private static string Texto(DbDataReader r, string coluna) => r[coluna] as string ?? "";
    private static string Data(DbDataReader r, string coluna, string formato) =>
        r[coluna] is DateTime d ? d.ToString(formato, CultureInfo.InvariantCulture) : "";
    private static DateTime? ParaData(string valor, string formato) =>
        valor.Length == 0 ? null : DateTime.ParseExact(valor, formato, CultureInfo.InvariantCulture);
}
