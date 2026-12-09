using System.Globalization;
using System.Text.Json.Serialization;

namespace Api;

/// <summary>Resposta de erro de uma operação: mensagem para a tela e código HTTP.</summary>
public record Falha(string Mensagem, int Codigo = 400);
public record Alteracao(Candidate? Candidato, Falha? Falha);

/// <summary>
/// Um candidato com tudo o que o RH acompanha: contato, cargos marcados, currículo, situação, entrevistas e histórico.
/// Os nomes dos campos (em português) são os mesmos do JSON trocado com a tela.
/// </summary>
public class Candidate
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string Telefone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Cidade { get; set; } = "";
    /// <summary>Áreas em que o candidato se encaixa (caixinhas marcadas), na ordem da tabela Cargos.</summary>
    public List<string> Cargos { get; set; } = [];
    /// <summary>Cargo digitado antes das caixinhas e que não bateu com a lista. Aparece só enquanto não há caixinha marcada.</summary>
    public string CargoAntigo { get; set; } = "";
    public string Escolaridade { get; set; } = "";
    public string Resumo { get; set; } = "";
    public string Palavras { get; set; } = "";
    public string Recebido { get; set; } = Datas.Hoje;
    public string Origem { get; set; } = "";
    public string Salario { get; set; } = "";
    public string Disponibilidade { get; set; } = "";
    public string Arquivo { get; set; } = "";
    public string ArquivoId { get; set; } = "";
    public string Texto { get; set; } = "";
    /// <summary>Situação atual no passo a passo. Desde guarda o dia em que ela começou.</summary>
    public string Status { get; set; } = "Novo";
    public string Desde { get; set; } = Datas.Hoje;
    public string Motivo { get; set; } = "";
    public string Obs { get; set; } = "";
    public bool Autorizou { get; set; }
    public string AutorizouEm { get; set; } = "";
    /// <summary>Número da edição. Se outra pessoa salvou primeiro, a versão não bate e a API responde 409 em vez de sobrescrever.</summary>
    public int Versao { get; set; } = 1;
    public List<Interview> Entrevistas { get; set; } = [];
    public List<Event> Historico { get; set; } = [];

    /// <summary>
    /// Data em que o cadastro encerrado deve ser revisado (guarda dos dados pessoais): 6 meses depois do encerramento, ou
    /// 12 meses depois da autorização quando é "Possíveis candidatos" e a pessoa autorizou guardar o currículo.
    /// Vazio enquanto o processo está aberto. Não é gravado: é calculado a cada leitura.
    /// </summary>
    public string RevisarEm
    {
        get
        {
            if (Status is not ("Não admitido" or "Desistiu" or "Possíveis candidatos")) return "";
            var autorizado = Status == "Possíveis candidatos" && Autorizou && Datas.Valida(AutorizouEm, "yyyy-MM-dd");
            return DateOnly.ParseExact(autorizado ? AutorizouEm : Desde, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                .AddMonths(autorizado ? 12 : 6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Ao menos uma entrevista realizada e nenhuma aguardando resultado.</summary>
    public bool EntrevistasConcluidas() =>
        Entrevistas.All(e => e.Resultado != "Aguardando") && Entrevistas.Any(e => e.Resultado is "Aprovado" or "Reprovado");

    /// <summary>Anota no começo do histórico (o mais novo primeiro). O banco só grava os eventos marcados como Novo.</summary>
    public void Log(string quem, string texto) =>
        Historico.Insert(0, new Event(DateTime.Now.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), quem, texto) { Novo = true });

    /// <summary>
    /// As entrevistas movem o cadastro sozinhas: com alguma aguardando resultado ele vira "Entrevista agendada", e com todas
    /// resolvidas (e ao menos uma aprovada ou reprovada) vira "Entrevistado". Cada linha do "switch" diz "situação atual,
    /// quando a condição vale, vai para tal situação"; o sublinhado (_) é o caso restante e mantém a situação.
    /// </summary>
    public void AdvanceAfterInterview(string quem)
    {
        var aguardando = Entrevistas.Any(e => e.Resultado == "Aguardando");
        var proxima = Status switch
        {
            "Triagem" or "Entrevistado" when aguardando => "Entrevista agendada",
            "Triagem" or "Entrevista agendada" when EntrevistasConcluidas() => "Entrevistado",
            "Entrevistado" when !EntrevistasConcluidas() => "Entrevista agendada",
            _ => Status
        };
        if (proxima == Status) return;
        Status = proxima;
        Desde = Datas.Hoje;
        Motivo = "";
        Log(quem, $"Situação: {proxima} (automático)");
    }
}

public record Event(string Quando, string Quem, string Texto)
{
    /// <summary>Ainda não gravado no banco.</summary>
    [JsonIgnore] public bool Novo { get; init; }
}

public class Interview
{
    public int Id { get; set; }
    public string Data { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string Quem { get; set; } = "";
    public string Resultado { get; set; } = "Aguardando";
    public string Obs { get; set; } = "";
    public int Versao { get; set; } = 1;
    /// <summary>Precisa ser regravada no banco.</summary>
    [JsonIgnore] public bool Alterada { get; set; }

    public string? Validate(Opcoes opcoes)
    {
        if (!Datas.Valida(Data, "yyyy-MM-ddTHH:mm")) return "Informe a data e a hora da entrevista.";
        if (!opcoes.Tipos.Contains(Tipo)) return "Tipo de entrevista inválido.";
        if (!Listas.Resultados.Contains(Resultado)) return "Resultado inválido.";
        Quem = Quem?.Trim() ?? "";
        Obs ??= "";
        return Quem.Length > 100 || Obs.Length > 4000 ? "Texto longo demais." : null;
    }
}

/// <summary>
/// Somente os campos que a tela de cadastro pode alterar. "record" é um tipo só de dados, com construtor pronto.
/// "string?" aceita nulo porque a tela pode mandar o campo vazio: Validate confere tudo e ApplyTo copia para o cadastro.
/// </summary>
public record ProfileInput(
    string? Nome, string? Telefone, string? Email, string? Cidade, List<string>? Cargos, string? Escolaridade,
    string? Resumo, string? Palavras, string? Recebido, string? Origem, string? Salario, string? Disponibilidade, int Versao)
{
    private List<string> Escolhidos() => [.. (Cargos ?? []).Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct()];

    public string? Validate(Opcoes opcoes)
    {
        if (string.IsNullOrWhiteSpace(Nome)) return "Informe o nome.";
        if (Telefone is null || !Telefone.Any(char.IsDigit)) return "Informe o telefone.";
        var escolhidos = Escolhidos();
        if (escolhidos.Count == 0) return "Marque pelo menos um cargo pretendido.";
        if (escolhidos.Any(x => !opcoes.Cargos.Contains(x))) return "Há um cargo marcado que não está mais na lista. Desmarque-o ou atualize a página.";
        if (!string.IsNullOrWhiteSpace(Email) && !Email.Contains('@')) return "E-mail inválido.";
        if (!Datas.Valida(Recebido, "yyyy-MM-dd")) return "Informe a data de recebimento.";
        if (!opcoes.Escolaridades.Contains(Escolaridade)) return "Escolaridade inválida.";
        if (!opcoes.Origens.Contains(Origem)) return "Origem inválida.";
        // Os limites de tamanho são os das colunas do banco: estourar aqui gera uma mensagem clara, em vez de um erro do SQL Server.
        if (Nome.Length > 150 || Telefone.Length > 40 || Email?.Length > 150 || Cidade?.Length > 100
            || Salario?.Length > 50 || Disponibilidade?.Length > 100 || Palavras?.Length > 500 || Resumo?.Length > 4000)
            return "Texto longo demais.";
        return null;
    }

    public void ApplyTo(Candidate c)
    {
        static string T(string? v) => v?.Trim() ?? "";
        c.Nome = T(Nome); c.Telefone = T(Telefone); c.Email = T(Email); c.Cidade = T(Cidade); c.Cargos = Escolhidos();
        c.Escolaridade = T(Escolaridade); c.Resumo = T(Resumo); c.Palavras = T(Palavras); c.Recebido = T(Recebido);
        c.Origem = T(Origem); c.Salario = T(Salario); c.Disponibilidade = T(Disponibilidade);
    }
}

/// <summary>Pedido de mudança de situação, com o que cada destino exige (motivo da não admissão, data da autorização).</summary>
public record StatusInput(string? Status, string? Motivo, string? Obs, bool Autorizou, string? AutorizouEm)
{
    public string? Validate(Opcoes opcoes)
    {
        if (!Listas.Situacoes.Contains(Status)) return "Situação inválida.";
        if (Status == "Não admitido" && !opcoes.Motivos.Contains(Motivo)) return "Escolha o motivo da não admissão.";
        if (Status == "Não admitido" && Motivo == "Outro" && string.IsNullOrWhiteSpace(Obs)) return "Descreva o motivo na observação.";
        if (Status == "Possíveis candidatos" && Autorizou && !Datas.Valida(AutorizouEm, "yyyy-MM-dd")) return "Informe a data da autorização.";
        return Obs?.Length > 4000 ? "Observação longa demais." : null;
    }

    public void ApplyTo(Candidate c)
    {
        if (c.Status != Status) c.Desde = Datas.Hoje;
        c.Status = Status!;
        c.Motivo = Status == "Não admitido" ? Motivo! : "";
        // A observação pertence ao encerramento; avançar de etapa não apaga a que existe.
        if (Fluxo.Encerrada(c.Status)) c.Obs = Obs?.Trim() ?? "";
        c.Autorizou = Status == "Possíveis candidatos" && Autorizou;
        c.AutorizouEm = c.Autorizou ? AutorizouEm! : "";
    }
}
