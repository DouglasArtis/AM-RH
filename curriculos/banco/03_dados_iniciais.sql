/* A.M RH, script 03: preenche as listas de opções das telas. Não cria candidatos nem usuários.
   O padrão "INSERT ... SELECT ... WHERE NOT EXISTS" inclui só as linhas que ainda não existem, por isso pode rodar de novo.
   A coluna Ordem define a posição na tela (menor primeiro).
   Pode ser executado mais de uma vez: só inclui o que ainda não existe.
   Para acrescentar uma opção, inclua uma linha e execute de novo.
   O motivo "Outro" é usado pelo sistema (exige observação): não renomeie. */
USE AMRH;
GO

INSERT INTO dbo.Escolaridades (Nome, Ordem)
SELECT novo.Nome, novo.Ordem
FROM (VALUES
    (N'Fundamental incompleto', 10),
    (N'Fundamental completo', 20),
    (N'Médio incompleto', 30),
    (N'Médio completo', 40),
    (N'Técnico', 50),
    (N'Superior cursando', 60),
    (N'Superior completo', 70)
) AS novo (Nome, Ordem)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Escolaridades AS atual WHERE atual.Nome = novo.Nome);
GO

INSERT INTO dbo.Origens (Nome, Ordem)
SELECT novo.Nome, novo.Ordem
FROM (VALUES
    (N'Presencial', 10),
    (N'Indicação', 20),
    (N'Site', 30),
    (N'E-mail', 40)
) AS novo (Nome, Ordem)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Origens AS atual WHERE atual.Nome = novo.Nome);
GO

INSERT INTO dbo.MotivosNaoAdmissao (Nome, Ordem)
SELECT novo.Nome, novo.Ordem
FROM (VALUES
    (N'Experiência não atende à vaga', 10),
    (N'Falta curso ou habilitação exigida', 20),
    (N'Pretensão salarial acima da faixa', 30),
    (N'Horário ou turno incompatível', 40),
    (N'Não compareceu à entrevista', 50),
    (N'Outro candidato selecionado', 60),
    (N'Vaga cancelada', 70),
    (N'Outro', 80)
) AS novo (Nome, Ordem)
WHERE NOT EXISTS (SELECT 1 FROM dbo.MotivosNaoAdmissao AS atual WHERE atual.Nome = novo.Nome);
GO

INSERT INTO dbo.TiposEntrevista (Nome, Ordem)
SELECT novo.Nome, novo.Ordem
FROM (VALUES
    (N'RH', 10),
    (N'Gestor', 20),
    (N'Teste prático', 30)
) AS novo (Nome, Ordem)
WHERE NOT EXISTS (SELECT 1 FROM dbo.TiposEntrevista AS atual WHERE atual.Nome = novo.Nome);
GO
