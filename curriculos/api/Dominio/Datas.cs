using System.Globalization;

namespace Api;

/// <summary>
/// Datas do sistema. Elas viajam como texto "aaaa-mm-dd", e CultureInfo.InvariantCulture impede que o idioma
/// configurado no servidor mude o formato.
/// </summary>
public static class Datas
{
    /// <summary>Dia de hoje no relógio do servidor.</summary>
    public static string Hoje => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    /// <summary>Confere o formato exato e um ano plausível (1900 a 2200). "out var d" recebe a data lida pelo TryParseExact.</summary>
    public static bool Valida(string? valor, string formato) =>
        DateTime.TryParseExact(valor, formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 1900 and <= 2200;
}
