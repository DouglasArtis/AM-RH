namespace Api;

/// <summary>
/// Pessoa que usa o sistema. A senha nunca é guardada: só o hash gerado pelo ASP.NET Identity.
/// Selo é um código que muda quando a senha ou o acesso mudam, e todo cookie com o selo antigo deixa de valer.
/// FalhasLogin e BloqueadoAte implementam o bloqueio por tentativas erradas.
/// </summary>
public class Usuario
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string Nome { get; set; } = "";
    public string Perfil { get; set; } = "RH";
    public string SenhaHash { get; set; } = "";
    public bool TrocarSenha { get; set; } = true;
    public bool Ativo { get; set; } = true;
    public int FalhasLogin { get; set; }
    public DateTime? BloqueadoAte { get; set; }
    public Guid Selo { get; set; } = Guid.NewGuid();
}
