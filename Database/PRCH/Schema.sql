-- ============================================================================================================
-- PRCH: purchase tables added after databases were first made. Microsoft SQL Server (T-SQL). Safe to rerun.
-- Run by the backend on start (Data/DatabaseSetup.cs). A new database already has them (EnsureCreated, same
-- definitions as the model); this brings an existing one up to date.
--
--   PRCH_SPAY   payments to a supplier on account (Models/PRCH/SupplierPayment.cs); split over the supplier's
--               unpaid bills as PRCH_PYMT rows with SupplierPaymentId set - Services/PRCH/SupplierAccountService.cs
-- ============================================================================================================

IF OBJECT_ID('PRCH_SPAY', 'U') IS NULL
  CREATE TABLE [PRCH_SPAY] (
    [Id] int NOT NULL IDENTITY,
    [TenantId] int NOT NULL,
    [Reference] nvarchar(30) NOT NULL,
    [SupplierId] int NULL,
    [SupplierName] nvarchar(150) NOT NULL,
    [Amount] decimal(18,2) NOT NULL,
    [Method] nvarchar(30) NOT NULL,
    [PaymentRef] nvarchar(60) NULL,
    [Date] datetime2 NOT NULL,
    [Notes] nvarchar(500) NULL,
    [CreatedBy] nvarchar(150) NULL,
    [CreatedAt] datetime2 NOT NULL,
    [DeletedAt] datetime2 NULL,
    [DeletedBy] nvarchar(150) NULL,
    [IsDeleted] bit NOT NULL,
    CONSTRAINT [PK_PRCH_SPAY] PRIMARY KEY ([Id])
  );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_PRCH_SPAY_TenantId_SupplierName' AND [object_id] = OBJECT_ID('PRCH_SPAY'))
  CREATE INDEX [IX_PRCH_SPAY_TenantId_SupplierName] ON [PRCH_SPAY] ([TenantId], [SupplierName]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_PRCH_SPAY_Amount')
  ALTER TABLE [PRCH_SPAY] ADD CONSTRAINT [CK_PRCH_SPAY_Amount] CHECK ([Amount] > 0);
GO

-- a supplier payment's share of one bill
IF COL_LENGTH('PRCH_PYMT', 'SupplierPaymentId') IS NULL
  ALTER TABLE [PRCH_PYMT] ADD [SupplierPaymentId] int NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_PRCH_PYMT_SupplierPaymentId' AND [object_id] = OBJECT_ID('PRCH_PYMT'))
  CREATE INDEX [IX_PRCH_PYMT_SupplierPaymentId] ON [PRCH_PYMT] ([SupplierPaymentId]);
GO
