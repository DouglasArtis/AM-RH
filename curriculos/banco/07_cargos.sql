/* A.M RH: cargos pretendidos em "caixinhas" (lista que você pode ampliar) e conversão dos cargos digitados antes.
   Execute DEPOIS dos scripts 01, 02 e 03. Pode ser executado de novo sem estragar nada.

   COMO AMPLIAR DEPOIS (execute no SSMS; a tela mostra o novo cargo ao ser recarregada, com F5):
     INSERT INTO dbo.Cargos (Nome, Ordem) VALUES (N'Nova área', 180);
   Para tirar uma área da tela sem perder o histórico dos candidatos que a têm:
     UPDATE dbo.Cargos SET Ativo = 0 WHERE Nome = N'Estágio';
   Para trocar a posição na tela, mude a coluna Ordem (menor aparece primeiro).
   Para renomear (vale para todos os candidatos de uma vez):
     UPDATE dbo.Cargos SET Nome = N'Novo nome' WHERE Nome = N'Nome antigo';
   Não apague linhas de dbo.Cargos que já foram usadas: desative. */
USE AMRH;
GO

-- 1. A lista de cargos.
IF OBJECT_ID(N'dbo.Cargos', N'U') IS NULL
CREATE TABLE dbo.Cargos (
    Id     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Cargos PRIMARY KEY,
    Nome   nvarchar(100) NOT NULL CONSTRAINT UQ_Cargos_Nome UNIQUE,
    Ordem  int           NOT NULL CONSTRAINT DF_Cargos_Ordem DEFAULT (0),
    Ativo  bit           NOT NULL CONSTRAINT DF_Cargos_Ativo DEFAULT (1)
);

-- 2. Quais cargos cada candidato marcou (um candidato pode ter vários).
IF OBJECT_ID(N'dbo.CandidatoCargos', N'U') IS NULL
CREATE TABLE dbo.CandidatoCargos (
    CandidatoId int NOT NULL CONSTRAINT FK_CandidatoCargos_Candidato REFERENCES dbo.Candidatos (Id) ON DELETE CASCADE,
    CargoId     int NOT NULL CONSTRAINT FK_CandidatoCargos_Cargo REFERENCES dbo.Cargos (Id),
    CONSTRAINT PK_CandidatoCargos PRIMARY KEY (CandidatoId, CargoId)
);
-- Para o filtro "quem tem este cargo".
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CandidatoCargos_Cargo' AND object_id = OBJECT_ID(N'dbo.CandidatoCargos'))
    CREATE INDEX IX_CandidatoCargos_Cargo ON dbo.CandidatoCargos (CargoId, CandidatoId);
GO

-- 3. Os cargos iniciais (só entram os que ainda não existem).
INSERT INTO dbo.Cargos (Nome, Ordem)
SELECT v.Nome, v.Ordem
FROM (VALUES
    (N'Auxiliar de Produção', 10), (N'Estágio', 20), (N'Manutenção', 30), (N'Qualidade', 40),
    (N'Auxiliar Administrativo', 50), (N'Financeiro', 60), (N'Contabilidade', 70), (N'Ferramentaria', 80),
    (N'Expedição', 90), (N'Logística', 100), (N'Operador de Máquina', 110), (N'T.I', 120),
    (N'Comercial', 130), (N'Atendimento', 140), (N'SST', 150), (N'PCP', 160), (N'Gestão', 170)
) AS v (Nome, Ordem)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Cargos AS g WHERE g.Nome = v.Nome);
GO

-- 4. O texto digitado antes passa a se chamar CargoAntigo (e deixa de ser obrigatório).
IF COL_LENGTH(N'dbo.Candidatos', N'Cargo') IS NOT NULL
    EXEC sp_rename N'dbo.Candidatos.Cargo', N'CargoAntigo', N'COLUMN';
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_Candidatos_CargoAntigo')
    ALTER TABLE dbo.Candidatos ADD CONSTRAINT DF_Candidatos_CargoAntigo DEFAULT (N'') FOR CargoAntigo;
GO

-- 5. Converte o que bate com a lista (sem diferenciar maiúsculas, minúsculas e acentos).
--    O que não bate fica em CargoAntigo, visível na tela até o RH marcar as caixinhas.
INSERT INTO dbo.CandidatoCargos (CandidatoId, CargoId)
SELECT c.Id, g.Id
FROM dbo.Candidatos AS c
JOIN dbo.Cargos AS g ON g.Nome = LTRIM(RTRIM(c.CargoAntigo)) COLLATE Latin1_General_100_CI_AI
WHERE NOT EXISTS (SELECT 1 FROM dbo.CandidatoCargos AS x WHERE x.CandidatoId = c.Id AND x.CargoId = g.Id);

UPDATE c SET CargoAntigo = N''
FROM dbo.Candidatos AS c
WHERE c.CargoAntigo <> N'' AND EXISTS (SELECT 1 FROM dbo.CandidatoCargos AS x WHERE x.CandidatoId = c.Id);
GO

-- 6. Permissões da conta do IIS (só se o script 04 já foi executado).
IF DATABASE_PRINCIPAL_ID(N'amrh_aplicacao') IS NOT NULL
BEGIN
    GRANT SELECT                 ON dbo.Cargos          TO amrh_aplicacao;
    GRANT SELECT, INSERT, DELETE ON dbo.CandidatoCargos TO amrh_aplicacao;
END;
GO

-- Conferência: quantos candidatos há por cargo, e quantos ainda estão só com o texto antigo.
SELECT g.Nome AS cargo, g.Ativo, COUNT(cc.CandidatoId) AS candidatos
FROM dbo.Cargos AS g LEFT JOIN dbo.CandidatoCargos AS cc ON cc.CargoId = g.Id
GROUP BY g.Nome, g.Ordem, g.Ativo ORDER BY g.Ordem, g.Nome;
SELECT COUNT(*) AS candidatos_so_com_texto_antigo
FROM dbo.Candidatos AS c WHERE c.CargoAntigo <> N'' AND NOT EXISTS (SELECT 1 FROM dbo.CandidatoCargos AS x WHERE x.CandidatoId = c.Id);
GO
