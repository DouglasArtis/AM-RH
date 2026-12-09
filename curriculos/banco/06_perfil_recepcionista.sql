/* A.M RH: atualização para quem criou o banco antes do perfil Recepcionista.
   No SQL Server Management Studio, abra este arquivo e pressione F5.
   Não apaga dados e pode ser executado mais de uma vez. Em um banco novo não é necessário. */
USE AMRH;
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE name = N'CK_Usuarios_Perfil' AND parent_object_id = OBJECT_ID(N'dbo.Usuarios')
             AND [definition] NOT LIKE N'%Recepcionista%')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    ALTER TABLE dbo.Usuarios DROP CONSTRAINT CK_Usuarios_Perfil;
    ALTER TABLE dbo.Usuarios WITH CHECK
        ADD CONSTRAINT CK_Usuarios_Perfil CHECK (Perfil IN (N'Administrador', N'RH', N'Recepcionista'));
    COMMIT;
END;
GO

SELECT name AS regra, [definition] AS definicao
FROM sys.check_constraints
WHERE name = N'CK_Usuarios_Perfil';
GO
