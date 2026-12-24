BEGIN TRANSACTION;
ALTER TABLE [ErpIntegrationProfiles] ADD [MaterialGetEnabled] bit NOT NULL DEFAULT CAST(1 AS bit);

ALTER TABLE [ErpIntegrationProfiles] ADD [MaterialQueryParametersJson] nvarchar(max) NULL;

ALTER TABLE [ErpIntegrationProfiles] ADD [OutboundDateTimeFormat] nvarchar(50) NOT NULL DEFAULT N'yyyy-MM-dd HH:mm:ss';

ALTER TABLE [ErpIntegrationProfiles] ADD [SupplierGetEnabled] bit NOT NULL DEFAULT CAST(1 AS bit);

ALTER TABLE [ErpIntegrationProfiles] ADD [SupplierQueryParametersJson] nvarchar(max) NULL;

ALTER TABLE [ErpIntegrationProfiles] ADD [TransactionPostEnabled] bit NOT NULL DEFAULT CAST(1 AS bit);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20260727092712_AddErpConfigurationFields', N'9.0.0');

COMMIT;
GO

