/* A.M RH, script 01: cria o banco de dados vazio. Faz parte da instalação nova, na ordem 01, 02, 03, 04 (só no servidor) e 07.
   No SQL Server Management Studio, conecte em localhost\SQLEXPRESS, abra este arquivo e pressione F5.
   Pode ser executado mais de uma vez sem apagar nada.
   Leitura rápida da sintaxe: "GO" separa blocos que o SSMS envia ao servidor um de cada vez; "N'texto'" é texto Unicode (acentos);
   "IF ... IS NULL" faz o script criar só o que ainda não existe. */
USE master;
GO

IF DB_ID(N'AMRH') IS NULL
    -- CI_AS = não diferencia maiúsculas de minúsculas, mas diferencia acentos: numa comparação do SQL, "joao" e "João" são valores diferentes.
    CREATE DATABASE AMRH COLLATE Latin1_General_100_CI_AS;
GO

-- No Express o banco pode nascer com AUTO_CLOSE ligado, o que deixa o primeiro acesso lento.
ALTER DATABASE AMRH SET AUTO_CLOSE OFF;
GO

-- Quem está lendo não fica travado por quem está gravando: a leitura usa uma cópia consistente em vez de esperar a gravação terminar.
IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'AMRH' AND is_read_committed_snapshot_on = 0)
    ALTER DATABASE AMRH SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
GO
