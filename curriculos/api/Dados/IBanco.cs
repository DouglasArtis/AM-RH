namespace Api;

/// <summary>
/// Tudo o que a aplicação pede ao banco. Há duas implementações: SqlBanco (SQL Server de verdade) e BancoSimulado
/// (pasta testes, um arquivo JSON usado pelos testes automáticos). As rotas só conhecem esta interface.
/// </summary>
public interface IBanco
{
    /// <summary>Listas de escolha das telas: situações, motivos, escolaridades, origens, tipos de entrevista e cargos ativos.</summary>
    Task<Opcoes> Opcoes();

    Task<Usuario?> UsuarioPorId(int id);
    Task<Usuario?> UsuarioPorLogin(string login);
    Task<List<Usuario>> Usuarios();
    /// <summary>Retorna null quando o login já existe.</summary>
    Task<Usuario?> CriarUsuario(Usuario novo);
    Task SalvarUsuario(Usuario usuario);
    /// <summary>Soma uma senha errada; ao chegar ao limite, bloqueia até a data (UTC).</summary>
    Task RegistrarFalhaDeLogin(int id, int limite, DateTime bloquearAte);
    /// <summary>Usado só pela verificação do banco: usuários reais são desativados, não excluídos.</summary>
    Task ExcluirUsuario(int id);

    /// <summary>Todos os candidatos, com entrevistas e cargos. O histórico só vem quando pedido (é do administrador).</summary>
    Task<List<Candidate>> Candidatos(bool comHistorico);
    Task<Candidate?> Candidato(int id);
    Task<Candidate> CriarCandidato(Candidate novo);
    /// <summary>Lê, altera e grava em uma única transação. Candidato e Falha nulos = não encontrado.</summary>
    Task<Alteracao> AlterarCandidato(int id, Func<Candidate, Falha?> mudar);
    /// <summary>Exclui o candidato e devolve o que foi excluído (a rota precisa do nome do arquivo para apagá-lo). Null = não achou.</summary>
    Task<Candidate?> ExcluirCandidato(int id);

    /// <summary>Registro de segurança (login, bloqueio, exclusão). A aplicação só inclui e lê esta tabela.</summary>
    Task Auditar(string login, string acao, string detalhe, string ip);
}
