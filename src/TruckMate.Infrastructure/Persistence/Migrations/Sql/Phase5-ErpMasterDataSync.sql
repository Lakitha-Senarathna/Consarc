BEGIN TRANSACTION;
ALTER TABLE [ErpIntegrationProfiles] ADD [DefaultMaterialType] nvarchar(100) NULL;

CREATE TABLE [ErpMasterDataSyncRuns] (
    [Id] bigint NOT NULL IDENTITY,
    [MasterDataType] int NOT NULL,
    [ErpIntegrationProfileId] int NOT NULL,
    [Status] int NOT NULL,
    [StartedAtUtc] datetime2 NOT NULL,
    [CompletedAtUtc] datetime2 NULL,
    [StartedByUserId] bigint NOT NULL,
    [StartedByUsernameSnapshot] nvarchar(100) NOT NULL,
    [ReceivedCount] int NOT NULL,
    [ValidCount] int NOT NULL,
    [InsertedCount] int NOT NULL,
    [UpdatedCount] int NOT NULL,
    [DeactivatedCount] int NOT NULL,
    [ReactivatedCount] int NOT NULL,
    [SkippedCount] int NOT NULL,
    [ConflictCount] int NOT NULL,
    [InvalidCount] int NOT NULL,
    [ErrorSummary] nvarchar(1000) NULL,
    [EndpointSnapshot] nvarchar(1000) NULL,
    [ResponseMappingSnapshot] nvarchar(max) NULL,
    [DurationMilliseconds] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_ErpMasterDataSyncRuns] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ErpMasterDataSyncRuns_Counts] CHECK ([ReceivedCount] >= 0 AND [ValidCount] >= 0 AND [InsertedCount] >= 0 AND [UpdatedCount] >= 0 AND [DeactivatedCount] >= 0 AND [ReactivatedCount] >= 0 AND [SkippedCount] >= 0 AND [ConflictCount] >= 0 AND [InvalidCount] >= 0)
);

CREATE TABLE [ErpMasterDataSyncItems] (
    [Id] bigint NOT NULL IDENTITY,
    [ErpMasterDataSyncRunId] bigint NOT NULL,
    [SourceIndex] int NOT NULL,
    [Action] int NOT NULL,
    [ExternalId] nvarchar(100) NULL,
    [Code] nvarchar(50) NULL,
    [NormalizedCode] nvarchar(50) NULL,
    [Name] nvarchar(200) NULL,
    [MaterialType] nvarchar(100) NULL,
    [RemoteIsActive] bit NULL,
    [ExistingLocalEntityId] int NULL,
    [ExistingSource] int NULL,
    [ExistingNameSnapshot] nvarchar(200) NULL,
    [Reason] nvarchar(1000) NULL,
    [ConflictResolution] int NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_ErpMasterDataSyncItems] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ErpMasterDataSyncItems_ErpMasterDataSyncRuns_ErpMasterDataSyncRunId] FOREIGN KEY ([ErpMasterDataSyncRunId]) REFERENCES [ErpMasterDataSyncRuns] ([Id]) ON DELETE CASCADE
);

CREATE INDEX [IX_ErpMasterDataSyncItems_Action] ON [ErpMasterDataSyncItems] ([Action]);

CREATE INDEX [IX_ErpMasterDataSyncItems_ErpMasterDataSyncRunId] ON [ErpMasterDataSyncItems] ([ErpMasterDataSyncRunId]);

CREATE INDEX [IX_ErpMasterDataSyncItems_NormalizedCode] ON [ErpMasterDataSyncItems] ([NormalizedCode]);

CREATE INDEX [IX_ErpMasterDataSyncRuns_ErpIntegrationProfileId] ON [ErpMasterDataSyncRuns] ([ErpIntegrationProfileId]);

CREATE INDEX [IX_ErpMasterDataSyncRuns_StartedByUserId] ON [ErpMasterDataSyncRuns] ([StartedByUserId]);

CREATE INDEX [IX_ErpMasterDataSyncRuns_Status] ON [ErpMasterDataSyncRuns] ([Status]);

CREATE INDEX [IX_ErpMasterDataSyncRuns_Type_StartedAtUtc] ON [ErpMasterDataSyncRuns] ([MasterDataType], [StartedAtUtc]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20260727100315_AddErpMasterDataSynchronizationHistory', N'9.0.0');

COMMIT;
GO

