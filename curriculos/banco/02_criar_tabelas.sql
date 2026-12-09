/* A.M RH, script 02: cria as tabelas. Pode ser executado mais de uma vez.
   Ele cria o que falta; não altera nem apaga tabelas que já existem.
   Mapa das tabelas:
     Usuarios, Auditoria                      quem acessa o sistema e o registro de segurança
     Escolaridades, Origens, MotivosNaoAdmissao, TiposEntrevista    listas das telas (editáveis por SQL)
     Candidatos, Entrevistas, Historico       o processo seletivo
     (Cargos e CandidatoCargos são criadas pelo script 07)
   Leitura rápida da sintaxe: IDENTITY gera o número sozinho; PRIMARY KEY identifica a linha; UNIQUE impede repetição;
   CHECK limita os valores aceitos; DEFAULT preenche quando nada é informado; REFERENCES liga a outra tabela (chave estrangeira);
   ON DELETE CASCADE apaga as linhas filhas junto com a linha pai. */
USE AMRH;
GO
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.Usuarios', N'U') IS NULL
CREATE TABLE dbo.Usuarios (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Usuarios PRIMARY KEY,
    Login         nvarchar(50)     NOT NULL CONSTRAINT UQ_Usuarios_Login UNIQUE,
    Nome          nvarchar(100)    NOT NULL,
    Perfil        nvarchar(20)     NOT NULL CONSTRAINT CK_Usuarios_Perfil CHECK (Perfil IN (N'Administrador', N'RH', N'Recepcionista')),
    SenhaHash     nvarchar(400)    NOT NULL,  -- somente o hash (PBKDF2); a senha nunca é gravada
    TrocarSenha   bit              NOT NULL CONSTRAINT DF_Usuarios_TrocarSenha DEFAULT (1),
    Ativo         bit              NOT NULL CONSTRAINT DF_Usuarios_Ativo DEFAULT (1),
    FalhasLogin   int              NOT NULL CONSTRAINT DF_Usuarios_Falhas DEFAULT (0),
    BloqueadoAte  datetime2(0)     NULL,      -- horário UTC
    Selo          uniqueidentifier NOT NULL,  -- muda para encerrar as sessões abertas
    CriadoEm      datetime2(0)     NOT NULL CONSTRAINT DF_Usuarios_CriadoEm DEFAULT (SYSDATETIME())
);
GO

IF OBJECT_ID(N'dbo.Escolaridades', N'U') IS NULL
CREATE TABLE dbo.Escolaridades (
    Id     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Escolaridades PRIMARY KEY,
    Nome   nvarchar(60) NOT NULL CONSTRAINT UQ_Escolaridades_Nome UNIQUE,
    Ordem  int          NOT NULL
);
GO

IF OBJECT_ID(N'dbo.Origens', N'U') IS NULL
CREATE TABLE dbo.Origens (
    Id     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Origens PRIMARY KEY,
    Nome   nvarchar(60) NOT NULL CONSTRAINT UQ_Origens_Nome UNIQUE,
    Ordem  int          NOT NULL
);
GO

IF OBJECT_ID(N'dbo.MotivosNaoAdmissao', N'U') IS NULL
CREATE TABLE dbo.MotivosNaoAdmissao (
    Id     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MotivosNaoAdmissao PRIMARY KEY,
    Nome   nvarchar(100) NOT NULL CONSTRAINT UQ_MotivosNaoAdmissao_Nome UNIQUE,
    Ordem  int           NOT NULL
);
GO

IF OBJECT_ID(N'dbo.TiposEntrevista', N'U') IS NULL
CREATE TABLE dbo.TiposEntrevista (
    Id     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TiposEntrevista PRIMARY KEY,
    Nome   nvarchar(60) NOT NULL CONSTRAINT UQ_TiposEntrevista_Nome UNIQUE,
    Ordem  int          NOT NULL
);
GO

IF OBJECT_ID(N'dbo.Candidatos', N'U') IS NULL
CREATE TABLE dbo.Candidatos (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Candidatos PRIMARY KEY,
    Nome               nvarchar(150)  NOT NULL,
    Telefone           nvarchar(40)   NOT NULL,
    Email              nvarchar(150)  NOT NULL CONSTRAINT DF_Candidatos_Email DEFAULT (N''),
    Cidade             nvarchar(100)  NOT NULL CONSTRAINT DF_Candidatos_Cidade DEFAULT (N''),
    Cargo              nvarchar(100)  NOT NULL,  -- texto livre da primeira versão; o script 07 troca por caixinhas e renomeia para CargoAntigo
    EscolaridadeId     int            NOT NULL CONSTRAINT FK_Candidatos_Escolaridade REFERENCES dbo.Escolaridades (Id),
    Resumo             nvarchar(4000) NOT NULL CONSTRAINT DF_Candidatos_Resumo DEFAULT (N''),
    PalavrasChave      nvarchar(500)  NOT NULL CONSTRAINT DF_Candidatos_Palavras DEFAULT (N''),
    RecebidoEm         date           NOT NULL,
    OrigemId           int            NOT NULL CONSTRAINT FK_Candidatos_Origem REFERENCES dbo.Origens (Id),
    PretensaoSalarial  nvarchar(50)   NOT NULL CONSTRAINT DF_Candidatos_Salario DEFAULT (N''),
    Disponibilidade    nvarchar(100)  NOT NULL CONSTRAINT DF_Candidatos_Disponibilidade DEFAULT (N''),
    ArquivoNome        nvarchar(260)  NOT NULL CONSTRAINT DF_Candidatos_ArquivoNome DEFAULT (N''),
    ArquivoId          nvarchar(50)   NOT NULL CONSTRAINT DF_Candidatos_ArquivoId DEFAULT (N''),  -- nome do arquivo na pasta protegida
    ArquivoTexto       nvarchar(max)  NOT NULL CONSTRAINT DF_Candidatos_ArquivoTexto DEFAULT (N''),
    -- A situação é o passo a passo do candidato. A mesma lista existe no código (Listas.cs); o CHECK impede valor fora dela mesmo se alguém gravar direto no banco.
    Situacao           nvarchar(30)   NOT NULL CONSTRAINT CK_Candidatos_Situacao CHECK (Situacao IN (
                           N'Novo', N'Triagem', N'Entrevista agendada', N'Entrevistado', N'Aprovado', N'Admitido',
                           N'Não admitido', N'Desistiu', N'Possíveis candidatos')),
    SituacaoDesde      date           NOT NULL,
    MotivoId           int            NULL CONSTRAINT FK_Candidatos_Motivo REFERENCES dbo.MotivosNaoAdmissao (Id),
    Observacao         nvarchar(4000) NOT NULL CONSTRAINT DF_Candidatos_Observacao DEFAULT (N''),
    Autorizou          bit            NOT NULL CONSTRAINT DF_Candidatos_Autorizou DEFAULT (0),
    AutorizouEm        date           NULL,
    Versao             int            NOT NULL CONSTRAINT DF_Candidatos_Versao DEFAULT (1),  -- evita que uma edição apague outra
    CriadoEm           datetime2(0)   NOT NULL CONSTRAINT DF_Candidatos_CriadoEm DEFAULT (SYSDATETIME()),
    AtualizadoEm       datetime2(0)   NOT NULL CONSTRAINT DF_Candidatos_AtualizadoEm DEFAULT (SYSDATETIME()),
    -- Regra de negócio no banco: "Não admitido" sempre tem motivo.
    CONSTRAINT CK_Candidatos_MotivoObrigatorio CHECK (Situacao <> N'Não admitido' OR MotivoId IS NOT NULL)
);
GO

IF OBJECT_ID(N'dbo.Entrevistas', N'U') IS NULL
CREATE TABLE dbo.Entrevistas (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Entrevistas PRIMARY KEY,
    CandidatoId    int            NOT NULL CONSTRAINT FK_Entrevistas_Candidato REFERENCES dbo.Candidatos (Id) ON DELETE CASCADE,
    DataHora       datetime2(0)   NOT NULL,
    TipoId         int            NOT NULL CONSTRAINT FK_Entrevistas_Tipo REFERENCES dbo.TiposEntrevista (Id),
    Entrevistador  nvarchar(100)  NOT NULL CONSTRAINT DF_Entrevistas_Entrevistador DEFAULT (N''),
    Resultado      nvarchar(30)   NOT NULL CONSTRAINT CK_Entrevistas_Resultado CHECK (Resultado IN (
                       N'Aguardando', N'Aprovado', N'Reprovado', N'Não compareceu')),
    Observacao     nvarchar(4000) NOT NULL CONSTRAINT DF_Entrevistas_Observacao DEFAULT (N''),
    Versao         int            NOT NULL CONSTRAINT DF_Entrevistas_Versao DEFAULT (1),
    CriadoEm       datetime2(0)   NOT NULL CONSTRAINT DF_Entrevistas_CriadoEm DEFAULT (SYSDATETIME())
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Entrevistas_Candidato')
    CREATE INDEX IX_Entrevistas_Candidato ON dbo.Entrevistas (CandidatoId, DataHora);
GO

-- Histórico de cada candidato: quem fez o quê e quando. Só o administrador vê. Sai junto com o candidato (cascata).
IF OBJECT_ID(N'dbo.Historico', N'U') IS NULL
CREATE TABLE dbo.Historico (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Historico PRIMARY KEY,
    CandidatoId  int           NOT NULL CONSTRAINT FK_Historico_Candidato REFERENCES dbo.Candidatos (Id) ON DELETE CASCADE,
    Quando       datetime2(0)  NOT NULL,
    Usuario      nvarchar(100) NOT NULL,
    Texto        nvarchar(300) NOT NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Historico_Candidato')
    CREATE INDEX IX_Historico_Candidato ON dbo.Historico (CandidatoId, Id);
GO

-- Registro de segurança: acessos, usuários e exclusões. A aplicação só inclui e lê.
IF OBJECT_ID(N'dbo.Auditoria', N'U') IS NULL
CREATE TABLE dbo.Auditoria (
    Id       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Auditoria PRIMARY KEY,
    Quando   datetime2(0)  NOT NULL CONSTRAINT DF_Auditoria_Quando DEFAULT (SYSDATETIME()),
    Login    nvarchar(50)  NOT NULL,
    Acao     nvarchar(50)  NOT NULL,
    Detalhe  nvarchar(300) NOT NULL,
    Ip       nvarchar(45)  NOT NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Auditoria_Quando')
    CREATE INDEX IX_Auditoria_Quando ON dbo.Auditoria (Quando);
GO
