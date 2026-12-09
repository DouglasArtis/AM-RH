/* A.M RH: só consulta. Mostra as tabelas criadas e quantos registros há em cada uma. */
USE AMRH;
GO
SELECT t.name AS tabela, SUM(p.rows) AS registros
FROM sys.tables AS t
JOIN sys.partitions AS p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
GROUP BY t.name
ORDER BY t.name;

SELECT TOP (20) Quando, Login, Acao, Detalhe, Ip FROM dbo.Auditoria ORDER BY Id DESC;
GO
