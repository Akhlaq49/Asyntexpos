-- ============================================================================================================
-- SYST: changes made offline in the desktop app and applied here (Services/SYST/Sync/SyncApplyMiddleware.cs).
-- One row per change: sent again (its answer was lost on the way), it is answered from here and not applied twice.
-- Microsoft SQL Server (T-SQL). Safe to rerun. Batches are separated by lines holding only GO (Data/SqlScript.cs).
-- ============================================================================================================

IF OBJECT_ID('SYST_SYNC', 'U') IS NULL
  CREATE TABLE [SYST_SYNC] (
    [OpId] nvarchar(36) NOT NULL CONSTRAINT [PK_SYST_SYNC] PRIMARY KEY,
    [TenantId] int NOT NULL,
    [DeviceId] nvarchar(36) NULL,
    [AppliedAtUtc] datetime2 NOT NULL,
    [ResponseStatus] int NULL,
    [ResponseBody] nvarchar(max) NULL,
    [Trace] nvarchar(max) NULL
  );
GO
