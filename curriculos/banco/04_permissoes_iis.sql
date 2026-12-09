/* A.M RH, script 04: permissões para publicar no IIS. NÃO é necessário para testar na sua máquina.
   A conta do site recebe um papel (amrh_aplicacao) com o mínimo necessário: ler as listas, gravar candidatos e usuários,
   só incluir na auditoria. Ela não consegue criar, alterar ou apagar tabelas, então uma falha no site não destrói o banco.
   Dá à conta do pool do IIS apenas o que a aplicação usa (sem criar, alterar ou apagar tabelas).
   Ajuste @conta antes de executar:
     - IIS e SQL Server na mesma máquina: IIS APPPOOL\NomeDoPool
     - SQL Server em outra máquina (domínio): DOMINIO\conta_do_pool   ou   DOMINIO\SERVIDORWEB$ */
USE AMRH;
GO
DECLARE @conta sysname = N'IIS APPPOOL\AMRH';

IF SUSER_ID(@conta) IS NULL
BEGIN
    DECLARE @login nvarchar(400) = N'CREATE LOGIN ' + QUOTENAME(@conta) + N' FROM WINDOWS';
    EXEC (@login);
END;

IF USER_ID(@conta) IS NULL
BEGIN
    DECLARE @usuario nvarchar(600) = N'CREATE USER ' + QUOTENAME(@conta) + N' FOR LOGIN ' + QUOTENAME(@conta);
    EXEC (@usuario);
END;

IF DATABASE_PRINCIPAL_ID(N'amrh_aplicacao') IS NULL
    EXEC (N'CREATE ROLE amrh_aplicacao');

DECLARE @membro nvarchar(400) = N'ALTER ROLE amrh_aplicacao ADD MEMBER ' + QUOTENAME(@conta);
EXEC (@membro);
GO

GRANT SELECT                         ON dbo.Escolaridades      TO amrh_aplicacao;
GRANT SELECT                         ON dbo.Origens            TO amrh_aplicacao;
GRANT SELECT                         ON dbo.MotivosNaoAdmissao TO amrh_aplicacao;
GRANT SELECT                         ON dbo.TiposEntrevista    TO amrh_aplicacao;
GRANT SELECT, INSERT, UPDATE         ON dbo.Usuarios           TO amrh_aplicacao;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.Candidatos         TO amrh_aplicacao;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.Entrevistas        TO amrh_aplicacao;
GRANT SELECT, INSERT, DELETE         ON dbo.Historico          TO amrh_aplicacao;
GRANT SELECT, INSERT                 ON dbo.Auditoria          TO amrh_aplicacao;
GO
IF OBJECT_ID(N'dbo.Cargos', N'U') IS NOT NULL
BEGIN
    GRANT SELECT ON dbo.Cargos TO amrh_aplicacao;
    GRANT SELECT, INSERT, DELETE ON dbo.CandidatoCargos TO amrh_aplicacao;
END;
GO
