namespace Api;

/// <summary>Currículos ficam em uma pasta fora do site, com nome gerado pelo sistema.</summary>
public sealed class Arquivos
{
    public const long MaxBytes = 10 * 1024 * 1024;
    private readonly string _pasta;

    public Arquivos(string pastaDeDados)
    {
        _pasta = Path.Combine(pastaDeDados, "curriculos");
        Directory.CreateDirectory(_pasta);
    }

    /// <summary>Grava com nome aleatório (Guid): o nome enviado pelo usuário nunca vira caminho em disco. Devolve o nome gerado.</summary>
    public string Gravar(byte[] bytes, string extensao)
    {
        var nome = $"{Guid.NewGuid():N}{extensao}";
        File.WriteAllBytes(Path.Combine(_pasta, nome), bytes);
        return nome;
    }

    /// <summary>Caminho completo do arquivo, ou null se não existe. Path.GetFileName descarta qualquer pasta do nome, então "..\" não sai da pasta dos currículos.</summary>
    public string? Caminho(string nome)
    {
        if (string.IsNullOrEmpty(nome)) return null;
        var caminho = Path.GetFullPath(Path.Combine(_pasta, Path.GetFileName(nome)));
        return File.Exists(caminho) ? caminho : null;
    }

    /// <summary>Apaga o arquivo se existir; nome vazio ou desconhecido não faz nada.</summary>
    public void Apagar(string? nome)
    {
        if (Caminho(nome ?? "") is { } caminho) File.Delete(caminho);
    }

    /// <summary>Confere o começo do arquivo: a extensão sozinha não prova o tipo.</summary>
    public static bool Confere(string extensao, byte[] b)
    {
        // As "assinaturas" são os primeiros bytes de cada formato (o PDF começa com %PDF-, o PNG com 89 50 4E 47). "u8" cria bytes a partir de um texto.
        bool Comeca(params byte[] assinatura) => b.AsSpan().StartsWith(assinatura);
        return extensao switch
        {
            ".pdf" => Comeca("%PDF-"u8.ToArray()),
            ".png" => Comeca(0x89, 0x50, 0x4E, 0x47),
            ".jpg" or ".jpeg" => Comeca(0xFF, 0xD8, 0xFF),
            ".docx" => Comeca(0x50, 0x4B, 0x03, 0x04),
            ".doc" => Comeca(0xD0, 0xCF, 0x11, 0xE0),
            _ => false
        };
    }

    /// <summary>Tipo de conteúdo (MIME) que o navegador usa para abrir o arquivo.</summary>
    public static string Tipo(string extensao) => extensao.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/msword"
    };
}
