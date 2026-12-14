-- Removes the rows and the table at uninstall. The database itself is never dropped by Installo.
IF OBJECT_ID(N'dbo.InstalloSample', N'U') IS NOT NULL
BEGIN
    DROP TABLE dbo.InstalloSample;
END
GO
