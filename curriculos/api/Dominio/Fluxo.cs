namespace Api;

/// <summary>
/// Regras do passo a passo do candidato. O caminho normal é Novo, Triagem, Entrevista agendada, Entrevistado, Aprovado e Admitido.
/// Não admitido, Desistiu e Possíveis candidatos são saídas do caminho. A tela mostra os passos; quem garante a ordem é a API.
/// Sintaxe: "x is A or B" é um padrão que vale se x for qualquer um dos valores; "switch" com "when" escolhe o
/// resultado pela situação atual e por uma condição extra; "Falha?" devolve null quando está tudo certo.
/// </summary>
public static class Fluxo
{
    /// <summary>Saídas do caminho: o processo terminou sem admissão.</summary>
    public static bool Encerrada(string situacao) => situacao is "Não admitido" or "Desistiu" or "Possíveis candidatos";
    /// <summary>Etapas que a Recepcionista consulta.</summary>
    public static bool VisivelNaRecepcao(string situacao) => situacao is "Novo" or "Triagem";
    /// <summary>Entrevista só entra depois da triagem e antes da decisão final.</summary>
    public static bool PodeAgendar(string situacao) => situacao is "Triagem" or "Entrevista agendada" or "Entrevistado";
    /// <summary>Depois de aprovado, o resultado das entrevistas não pode mais ser mudado.</summary>
    public static bool ResultadoTravado(string situacao) => situacao is "Aprovado" or "Admitido";

    /// <summary>
    /// Confere se o candidato pode ir para o destino pedido. Devolve null quando pode, ou a Falha com a mensagem para a tela.
    /// "Entrevista agendada" e "Entrevistado" não são pedidas aqui: mudam sozinhas quando uma entrevista é registrada.
    /// Admitido só reabre pelo administrador. Aprovado exige entrevistas concluídas.
    /// </summary>
    public static Falha? Mover(Candidate c, string destino, bool administrador)
    {
        if (Encerrada(destino))
            return c.Status switch
            {
                "Novo" => new Falha("Envie para triagem antes de encerrar.", 409),
                "Admitido" => new Falha("Candidato já admitido. Só o administrador pode reabrir o cadastro.", 409),
                _ => null
            };
        return destino switch
        {
            "Triagem" when c.Status == "Novo" => c.ArquivoId.Length > 0 ? null : new Falha("Anexe o currículo para enviar à triagem."),
            "Triagem" when Encerrada(c.Status) || (c.Status == "Admitido" && administrador) => null,
            "Aprovado" when c.Status == "Entrevistado" && c.EntrevistasConcluidas() => null,
            "Admitido" when c.Status == "Aprovado" => null,
            _ => new Falha("Esta etapa não está liberada. Confira em que passo o cadastro está.", 409)
        };
    }
}
