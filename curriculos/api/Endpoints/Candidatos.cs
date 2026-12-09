using Microsoft.AspNetCore.Authorization;

namespace Api;

/// <summary>
/// Rotas dos candidatos: listar, cadastrar, editar, mudar de situação, registrar entrevistas, anexar o currículo e excluir.
/// Cada rota de alteração usa o padrão "ler, alterar e gravar": entrega ao banco uma função (Func) que faz a mudança, e
/// se a função devolver uma Falha nada é gravado. As regras de passo ficam em Fluxo.cs; os limites por perfil ficam aqui.
/// Administrador e RH fazem tudo. A Recepcionista só cadastra, anexa o currículo e envia para a triagem.
/// Só o Administrador exclui e vê o histórico.
/// </summary>
public static class Candidatos
{
    private static readonly Falha SemPermissao = new("Seu perfil não permite essa ação.", 403);
    private static void SomenteRh(AuthorizationPolicyBuilder p) => p.RequireRole(Conta.Admin, Conta.Rh);
    // Versão desatualizada: alguém salvou antes. A tela recarrega e a pessoa edita de novo, sem apagar o trabalho do outro.
    private static readonly Falha Conflito = new("Outra pessoa alterou este cadastro. Feche, confira os dados atuais e edite novamente.", 409);

    public static void Mapear(RouteGroupBuilder api)
    {
        // Listas das telas (escolaridades, origens, cargos...). Vêm das tabelas do banco, então crescem sem recompilar.
        api.MapGet("/options", (IBanco banco) => banco.Opcoes());

        // Lista de candidatos. A recepção só recebe os que estão em Novo ou Triagem, sem entrevistas nem dados de encerramento.
        api.MapGet("/candidates", async (IBanco banco, HttpContext ctx) =>
        {
            var usuario = ctx.Atual();
            var lista = await banco.Candidatos(comHistorico: usuario.Perfil == Conta.Admin);
            return usuario.Completo()
                ? lista
                : lista.Where(c => Fluxo.VisivelNaRecepcao(c.Status)).Select(c => Visao(c, ctx)).ToList();
        });

        // Cadastro novo: valida, copia os campos, registra no histórico quem cadastrou e grava.
        api.MapPost("/candidates", async (ProfileInput input, IBanco banco, HttpContext ctx) =>
        {
            if (input.Validate(await banco.Opcoes()) is { } problema) return Conta.Erro(problema);
            var novo = new Candidate();
            input.ApplyTo(novo);
            novo.Log(ctx.Atual().Nome, "Cadastrou o candidato");
            return Results.Ok(Visao(await banco.CriarCandidato(novo), ctx));
        });

        // Edição dos dados. A versão enviada precisa ser a atual, senão é conflito (409). "{id:int}" só aceita número na rota.
        api.MapPut("/candidates/{id:int}", async (int id, ProfileInput input, IBanco banco, HttpContext ctx) =>
            input.Validate(await banco.Opcoes()) is { } problema
                ? Conta.Erro(problema)
                : await Alterar(banco, ctx, id, c =>
                {
                    if (c.Versao != input.Versao) return Conflito;
                    input.ApplyTo(c);
                    c.Versao++;
                    c.Log(ctx.Atual().Nome, "Editou os dados");
                    return null;
                })).RequireAuthorization(SomenteRh);

        // Mudança de situação. Fluxo.Mover decide se o destino é permitido; aqui entram as regras por perfil e o motivo da reabertura.
        api.MapPost("/candidates/{id:int}/status", async (int id, StatusInput input, IBanco banco, HttpContext ctx) =>
            input.Validate(await banco.Opcoes()) is { } problema
                ? Conta.Erro(problema)
                : await Alterar(banco, ctx, id, c =>
                {
                    var usuario = ctx.Atual();
                    // A recepção só faz uma coisa aqui: enviar um currículo novo para triagem.
                    if (!usuario.Completo() && input.Status != "Triagem") return SemPermissao;
                    if (!usuario.Completo() && c.Status != "Novo") return new Falha("Este currículo já foi enviado para triagem.", 409);
                    if (Fluxo.Mover(c, input.Status!, usuario.Perfil == Conta.Admin) is { } bloqueio) return bloqueio;
                    // Reabrir uma admissão é exceção do administrador e sempre deixa o motivo no histórico.
                    var reabreAdmissao = c.Status == "Admitido" && input.Status == "Triagem";
                    var motivo = input.Motivo?.Trim() ?? "";
                    if (reabreAdmissao && motivo.Length < 5) return new Falha("Informe o motivo para reabrir uma admissão.");
                    if (reabreAdmissao && motivo.Length > 200) return new Falha("O motivo passa de 200 caracteres.");
                    input.ApplyTo(c);
                    c.Log(usuario.Nome, reabreAdmissao ? $"Reabriu a admissão e voltou para a triagem. Motivo: {motivo}" : $"Situação: {c.Status}");
                    // Reaberto com entrevista ainda sem resultado: volta direto para o passo da entrevista.
                    if (c.Status == "Triagem" && c.Entrevistas.Any(e => e.Resultado == "Aguardando")) c.AdvanceAfterInterview(usuario.Nome);
                    return null;
                }));

        // Nova entrevista. Ao registrar, o cadastro muda de passo sozinho (AdvanceAfterInterview).
        api.MapPost("/candidates/{id:int}/interviews", async (int id, Interview input, IBanco banco, HttpContext ctx) =>
            input.Validate(await banco.Opcoes()) is { } problema
                ? Conta.Erro(problema)
                : await Alterar(banco, ctx, id, c =>
                {
                    if (!Fluxo.PodeAgendar(c.Status))
                        return new Falha("A entrevista é liberada depois da triagem e antes da decisão.", 409);
                    input.Id = 0; // quem numera é o banco
                    input.Versao = 1;
                    c.Entrevistas.Add(input);
                    c.Log(ctx.Atual().Nome, $"Registrou entrevista ({input.Tipo})");
                    c.AdvanceAfterInterview(ctx.Atual().Nome);
                    return null;
                })).RequireAuthorization(SomenteRh);

        // Edição de uma entrevista (resultado e observações). Cada entrevista tem a própria versão, com a mesma regra de conflito.
        api.MapPut("/candidates/{id:int}/interviews/{interviewId:int}",
            async (int id, int interviewId, Interview input, IBanco banco, HttpContext ctx) =>
                input.Validate(await banco.Opcoes()) is { } problema
                    ? Conta.Erro(problema)
                    : await Alterar(banco, ctx, id, c =>
                    {
                        var posicao = c.Entrevistas.FindIndex(e => e.Id == interviewId);
                        if (posicao < 0) return new Falha("Entrevista não encontrada.", 404);
                        if (c.Entrevistas[posicao].Versao != input.Versao) return Conflito;
                        var mudouResultado = c.Entrevistas[posicao].Resultado != input.Resultado;
                        if (mudouResultado && Fluxo.ResultadoTravado(c.Status))
                            return new Falha("Depois da aprovação, o resultado da entrevista não muda.", 409);
                        input.Id = interviewId;
                        input.Versao++;
                        input.Alterada = true;
                        c.Entrevistas[posicao] = input;
                        c.Log(ctx.Atual().Nome, $"Atualizou entrevista ({input.Tipo}): {input.Resultado}");
                        // Só anotar observações não muda o passo do cadastro.
                        if (mudouResultado) c.AdvanceAfterInterview(ctx.Atual().Nome);
                        return null;
                    })).RequireAuthorization(SomenteRh);

        // Exclusão definitiva, só do administrador. Entrevistas e histórico saem junto (cascata no banco), o arquivo é apagado e a ação vai para a auditoria.
        api.MapDelete("/candidates/{id:int}", async (int id, IBanco banco, Arquivos arquivos, HttpContext ctx) =>
        {
            var excluido = await banco.ExcluirCandidato(id);
            if (excluido is null) return Results.NotFound();
            await banco.Auditar(ctx.Atual().Login, "candidato-excluido", $"id {id}", Seguranca.Ip(ctx));
            Remover(arquivos, excluido.ArquivoId, ctx);
            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole(Conta.Admin));

        // ---------- Arquivo do currículo ----------
        // Anexa ou troca o currículo: valida tamanho (10 MB) e o começo do arquivo, grava em disco com nome gerado e só então atualiza o banco.
        // O texto lido do PDF no navegador chega no campo "texto" e alimenta a busca por conteúdo.
        api.MapPost("/candidates/{id:int}/file", async (int id, HttpRequest request, IBanco banco, Arquivos arquivos, HttpContext ctx) =>
        {
            if (!request.HasFormContentType) return Conta.Erro("Envie um arquivo.");
            var form = await request.ReadFormAsync();
            var file = form.Files.GetFile("arquivo");
            if (file is null || file.Length == 0) return Conta.Erro("Envie um arquivo.");
            if (file.Length > Arquivos.MaxBytes) return Conta.Erro("O arquivo passa de 10 MB.");

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            var extensao = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!Arquivos.Confere(extensao, bytes)) return Conta.Erro("Use um arquivo PDF, Word, JPG ou PNG válido.");
            if (await banco.Candidato(id) is not { } candidato) return Results.NotFound();
            if (BloqueioDeAnexo(ctx.Atual(), candidato) is { } recusa) return Conta.Erro(recusa.Mensagem, recusa.Codigo);

            var texto = form["texto"].ToString();
            var nome = Path.GetFileName(file.FileName);
            if (nome.Length > 200) nome = nome[..(200 - extensao.Length)] + extensao;
            var gravado = arquivos.Gravar(bytes, extensao);
            var anterior = "";
            var gravou = false;
            var resultado = await Alterar(banco, ctx, id, c =>
            {
                if (BloqueioDeAnexo(ctx.Atual(), c) is { } bloqueio) return bloqueio;
                anterior = c.ArquivoId;
                c.ArquivoId = gravado;
                c.Arquivo = nome;
                c.Texto = texto.Length > 50_000 ? texto[..50_000] : texto;
                c.Log(ctx.Atual().Nome, "Anexou currículo");
                gravou = true;
                return null;
            });
            // Apaga o arquivo substituído (ou o novo, se o candidato sumiu). Em caso de erro do banco,
            // o arquivo fica: um arquivo sobrando é melhor que um cadastro apontando para nada.
            Remover(arquivos, gravou ? anterior : gravado, ctx);
            return resultado;
        }).DisableAntiforgery(); // a proteção CSRF é o cabeçalho exigido em Seguranca.cs

        // Entrega o currículo ao navegador. A recepção só abre arquivos de candidatos que ainda enxerga.
        api.MapGet("/candidates/{id:int}/file", async (int id, IBanco banco, Arquivos arquivos, HttpContext ctx) =>
        {
            var c = await banco.Candidato(id);
            if (c is null || (!ctx.Atual().Completo() && !Fluxo.VisivelNaRecepcao(c.Status))
                || arquivos.Caminho(c.ArquivoId) is not { } caminho) return Results.NotFound();
            var tipo = Arquivos.Tipo(Path.GetExtension(c.ArquivoId));
            // PDF e imagem abrem na tela; Word é baixado.
            var baixarComo = tipo.StartsWith("application/vnd") || tipo == "application/msword" ? c.Arquivo : null;
            return Results.File(caminho, tipo, baixarComo);
        });
    }

    /// <summary>A recepção anexa apenas para completar um cadastro novo; trocar arquivo é do RH.</summary>
    private static Falha? BloqueioDeAnexo(Usuario usuario, Candidate c) =>
        usuario.Completo() || (c.Status == "Novo" && c.ArquivoId.Length == 0) ? null : SemPermissao;

    /// <summary>Retira da resposta o que o perfil não pode ver. O histórico é só do administrador.</summary>
    private static Candidate Visao(Candidate c, HttpContext ctx)
    {
        var usuario = ctx.Atual();
        if (usuario.Perfil != Conta.Admin) c.Historico = [];
        if (!usuario.Completo())
        {
            c.Entrevistas = [];
            c.Motivo = c.Obs = c.AutorizouEm = "";
            c.Autorizou = false;
        }
        return c;
    }

    /// <summary>Roda uma alteração no banco e converte o resultado em resposta HTTP: erro da regra, 404 ou o candidato atualizado.</summary>
    private static async Task<IResult> Alterar(IBanco banco, HttpContext ctx, int id, Func<Candidate, Falha?> mudar)
    {
        var (candidato, falha) = await banco.AlterarCandidato(id, mudar);
        if (falha is not null) return Conta.Erro(falha.Mensagem, falha.Codigo);
        return candidato is null ? Results.NotFound() : Results.Ok(Visao(candidato, ctx));
    }

    /// <summary>Um arquivo preso (antivírus, backup) não desfaz o que já foi gravado no banco.</summary>
    private static void Remover(Arquivos arquivos, string nome, HttpContext ctx)
    {
        try { arquivos.Apagar(nome); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ctx.RequestServices.GetRequiredService<ILogger<Arquivos>>().LogError(e, "Não foi possível apagar o arquivo {Nome}", nome);
        }
    }
}
