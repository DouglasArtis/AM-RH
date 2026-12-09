using System.Data.Common;
using System.Text.Json;

namespace Api;

public static class BancoPadrao
{
    public static IBanco Criar(string conexao) => new BancoSimulado(
        Environment.GetEnvironmentVariable("BANCO_SIMULADO") ?? Path.Combine(Path.GetTempPath(), "amrh-simulado.json"));
}

public sealed class BancoFora() : DbException("Banco simulado fora do ar.");

/// <summary>Imita o comportamento de SqlBanco guardando tudo em um arquivo JSON. Não testa o SQL.</summary>
public sealed class BancoSimulado(string arquivo) : IBanco
{
    private sealed class Dados
    {
        public List<Usuario> Usuarios { get; set; } = [];
        public List<Candidate> Candidatos { get; set; } = [];
        public List<string> Auditoria { get; set; } = [];
        public int Ultimo { get; set; }
    }

    private static readonly object Trava = new();

    private T Usar<T>(Func<Dados, T> acao, bool gravar = false)
    {
        lock (Trava)
        {
            if (File.Exists(arquivo + ".fora")) throw new BancoFora();
            var dados = File.Exists(arquivo) ? JsonSerializer.Deserialize<Dados>(File.ReadAllText(arquivo))! : new Dados();
            var resultado = acao(dados);
            if (gravar) File.WriteAllText(arquivo, JsonSerializer.Serialize(dados));
            return resultado;
        }
    }

    private static T Copia<T>(T valor) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(valor))!;

    public Task<Opcoes> Opcoes() => Task.FromResult(Usar(_ => new Opcoes(
        Listas.Situacoes,
        ["Perfil não aderente à vaga", "Vaga preenchida por outro candidato", "Vaga cancelada", "Outro"],
        ["Fundamental completo", "Médio completo", "Superior completo"],
        ["Presencial", "E-mail", "Indicação"],
        ["RH", "Gestor", "Teste prático"],
        Listas.Resultados,
        ["Auxiliar de Produção", "Estágio", "Manutenção", "Qualidade", "SST", "T.I"])));

    public Task<Usuario?> UsuarioPorId(int id) => Task.FromResult(Usar(d => d.Usuarios.Find(u => u.Id == id)));
    public Task<Usuario?> UsuarioPorLogin(string login) => Task.FromResult(Usar(d => d.Usuarios.Find(u => u.Login == login)));
    public Task<List<Usuario>> Usuarios() => Task.FromResult(Usar(d => d.Usuarios.OrderBy(u => u.Nome).ToList()));

    public Task<Usuario?> CriarUsuario(Usuario novo) => Task.FromResult(Usar(d =>
    {
        if (d.Usuarios.Any(u => u.Login == novo.Login)) return null;
        novo.Id = ++d.Ultimo;
        d.Usuarios.Add(novo);
        return novo;
    }, gravar: true));

    public Task SalvarUsuario(Usuario usuario) => Task.FromResult(Usar(d =>
        d.Usuarios[d.Usuarios.FindIndex(u => u.Id == usuario.Id)] = usuario, gravar: true));

    public Task RegistrarFalhaDeLogin(int id, int limite, DateTime bloquearAte) => Task.FromResult(Usar(d =>
    {
        var u = d.Usuarios.First(u => u.Id == id);
        if (++u.FalhasLogin >= limite) { u.FalhasLogin = 0; u.BloqueadoAte = bloquearAte; }
        return 0;
    }, gravar: true));

    public Task ExcluirUsuario(int id) => Task.FromResult(Usar(d => d.Usuarios.RemoveAll(u => u.Id == id), gravar: true));

    private static Candidate Ordenado(Candidate c, bool comHistorico)
    {
        c.Entrevistas = [.. c.Entrevistas.OrderBy(e => e.Data).ThenBy(e => e.Id)];
        if (!comHistorico) c.Historico = [];
        return c;
    }

    public Task<List<Candidate>> Candidatos(bool comHistorico) => Task.FromResult(Usar(d =>
        d.Candidatos.OrderByDescending(c => c.Id).Select(c => Ordenado(c, comHistorico)).ToList()));

    public Task<Candidate?> Candidato(int id) => Task.FromResult(Usar(d =>
        d.Candidatos.Find(c => c.Id == id) is { } c ? Ordenado(c, true) : null));

    public Task<Candidate> CriarCandidato(Candidate novo) => Task.FromResult(Usar(d =>
    {
        novo.Id = ++d.Ultimo;
        d.Candidatos.Add(novo);
        return Copia(novo);
    }, gravar: true));

    public Task<Alteracao> AlterarCandidato(int id, Func<Candidate, Falha?> mudar) => Task.FromResult(Usar(d =>
    {
        var posicao = d.Candidatos.FindIndex(c => c.Id == id);
        if (posicao < 0) return new Alteracao(null, null);
        var copia = Ordenado(Copia(d.Candidatos[posicao]), false);
        if (mudar(copia) is { } falha) return new Alteracao(null, falha);
        foreach (var e in copia.Entrevistas.Where(e => e.Id == 0)) e.Id = ++d.Ultimo;
        copia.Historico = [.. copia.Historico, .. d.Candidatos[posicao].Historico];
        d.Candidatos[posicao] = copia;
        return new Alteracao(Ordenado(Copia(copia), true), null);
    }, gravar: true));

    public Task<Candidate?> ExcluirCandidato(int id) => Task.FromResult(Usar(d =>
    {
        var c = d.Candidatos.Find(c => c.Id == id);
        d.Candidatos.Remove(c!);
        return c;
    }, gravar: true));

    public Task Auditar(string login, string acao, string detalhe, string ip) => Task.FromResult(Usar(d =>
    {
        d.Auditoria.Add($"{login}|{acao}|{detalhe}|{ip}");
        return 0;
    }, gravar: true));
}
