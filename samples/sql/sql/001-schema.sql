-- Creates the table and one row. Safe to run again (install and repair).
IF OBJECT_ID(N'dbo.InstalloSample', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InstalloSample
    (
        Id int NOT NULL PRIMARY KEY,
        Note nvarchar(100) NOT NULL
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.InstalloSample WHERE Id = 1)
BEGIN
    INSERT INTO dbo.InstalloSample (Id, Note) VALUES (1, N'Installed by Installo');
END
GO

PRINT N'Installo SQL sample: schema is ready.';
