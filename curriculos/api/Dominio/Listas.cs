namespace Api;

/// <summary>
/// Situações e resultados têm regra no código e restrição CHECK no banco.
/// As demais listas vêm das tabelas e podem ser ampliadas sem recompilar.
/// </summary>
public static class Listas
{
    public static readonly string[] Situacoes =
        ["Novo", "Triagem", "Entrevista agendada", "Entrevistado", "Aprovado", "Admitido", "Não admitido", "Desistiu", "Possíveis candidatos"];
    public static readonly string[] Resultados = ["Aguardando", "Aprovado", "Reprovado", "Não compareceu"];
}

/// <summary>Listas de escolha enviadas às telas (GET /api/options). Cargos traz só os ativos, na ordem da coluna Ordem.</summary>
public record Opcoes(string[] Situacoes, string[] Motivos, string[] Escolaridades, string[] Origens, string[] Tipos, string[] Resultados, string[] Cargos);
