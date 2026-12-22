-- ============================================================================================================
-- INVT: inventory additions EF can't describe. Microsoft SQL Server (T-SQL). Safe to rerun.
-- Run by the backend on start (Data/DatabaseSetup.cs) after Database/SYST/Procedures.sql; the tables themselves
-- are made from the model (EnsureCreated).
--
--   INVT_PPRC   the purchase price of each inventory product (one row per product), set on Inventory > Purchase
--               Prices; purchase orders take their unit cost from it.
--               Until someone enters it, it is the product's sale price (no margin) and follows it - Services/INVT/PurchasePriceService.cs
--   INVT_PROD   mobile phone spec columns (IsMobileDevice, RamGb, StorageGb, Chipset ...) for databases made before them
--   INVT_DEVC   single phones in stock, each with its serial / IMEI, received by Mobile Stock In (Models/INVT/DeviceUnit.cs,
--               Services/INVT/DeviceUnitService.cs)
-- ============================================================================================================

-- products: (TenantId, Id) is unique, so company tables can reference it
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'UX_Products_Tenant_Id' AND [object_id] = OBJECT_ID('INVT_PROD'))
  CREATE UNIQUE INDEX [UX_Products_Tenant_Id] ON [INVT_PROD] ([TenantId], [Id]);
GO

-- mobile phone specs on products
IF COL_LENGTH('INVT_PROD', 'IsMobileDevice') IS NULL
  ALTER TABLE [INVT_PROD] ADD [IsMobileDevice] bit NOT NULL CONSTRAINT [DF_INVT_PROD_IsMobileDevice] DEFAULT 0;
GO

IF COL_LENGTH('INVT_PROD', 'RamGb') IS NULL
  ALTER TABLE [INVT_PROD] ADD [RamGb] int NULL;
GO

IF COL_LENGTH('INVT_PROD', 'StorageGb') IS NULL
  ALTER TABLE [INVT_PROD] ADD [StorageGb] int NULL;
GO

IF COL_LENGTH('INVT_PROD', 'Chipset') IS NULL
  ALTER TABLE [INVT_PROD] ADD [Chipset] nvarchar(150) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'CpuCores') IS NULL
  ALTER TABLE [INVT_PROD] ADD [CpuCores] int NULL;
GO

IF COL_LENGTH('INVT_PROD', 'OperatingSystem') IS NULL
  ALTER TABLE [INVT_PROD] ADD [OperatingSystem] nvarchar(60) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'DisplaySize') IS NULL
  ALTER TABLE [INVT_PROD] ADD [DisplaySize] nvarchar(60) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'DisplayResolution') IS NULL
  ALTER TABLE [INVT_PROD] ADD [DisplayResolution] nvarchar(40) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'RefreshRateHz') IS NULL
  ALTER TABLE [INVT_PROD] ADD [RefreshRateHz] int NULL;
GO

IF COL_LENGTH('INVT_PROD', 'RearCamera') IS NULL
  ALTER TABLE [INVT_PROD] ADD [RearCamera] nvarchar(100) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'FrontCamera') IS NULL
  ALTER TABLE [INVT_PROD] ADD [FrontCamera] nvarchar(100) NULL;
GO

IF COL_LENGTH('INVT_PROD', 'BatteryCapacityMah') IS NULL
  ALTER TABLE [INVT_PROD] ADD [BatteryCapacityMah] int NULL;
GO

IF COL_LENGTH('INVT_PROD', 'Network') IS NULL
  ALTER TABLE [INVT_PROD] ADD [Network] nvarchar(100) NULL;
GO

-- single phones in stock (same definition as the model; a new database already has it)
IF OBJECT_ID('INVT_DEVC', 'U') IS NULL
  CREATE TABLE [INVT_DEVC] (
    [Id] int NOT NULL IDENTITY,
    [TenantId] int NOT NULL,
    [ProductId] int NOT NULL,
    [SerialNumber] nvarchar(100) NULL,
    [Imei] nvarchar(20) NULL,
    [Imei2] nvarchar(20) NULL,
    [Color] nvarchar(100) NULL,
    [Condition] nvarchar(20) NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'InStock',
    [PurchaseCost] decimal(18,2) NOT NULL,
    [SupplierName] nvarchar(150) NULL,
    [PurchaseId] int NULL,
    [PurchaseItemId] int NULL,
    [SaleId] int NULL,
    [SoldAt] datetime2 NULL,
    [BatteryHealthPercent] decimal(5,1) NULL,
    [BatteryCycleCount] int NULL,
    [OsVersion] nvarchar(60) NULL,
    [BuildNumber] nvarchar(150) NULL,
    [SecurityPatch] nvarchar(20) NULL,
    [UsbDeviceId] nvarchar(128) NULL,
    [SpecsJson] nvarchar(max) NULL,
    [Notes] nvarchar(500) NULL,
    [ReceivedAt] datetime2 NOT NULL,
    [CreatedBy] nvarchar(150) NULL,
    [CreatedAt] datetime2 NOT NULL,
    [DeletedAt] datetime2 NULL,
    [DeletedBy] nvarchar(150) NULL,
    [IsDeleted] bit NOT NULL,
    CONSTRAINT [PK_INVT_DEVC] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_INVT_DEVC_INVT_PROD_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [INVT_PROD] ([Id]) ON DELETE NO ACTION
  );
GO

IF COL_LENGTH('INVT_DEVC', 'PurchaseItemId') IS NULL
  ALTER TABLE [INVT_DEVC] ADD [PurchaseItemId] int NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_INVT_DEVC_ProductId' AND [object_id] = OBJECT_ID('INVT_DEVC'))
  CREATE INDEX [IX_INVT_DEVC_ProductId] ON [INVT_DEVC] ([ProductId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_INVT_DEVC_PurchaseId' AND [object_id] = OBJECT_ID('INVT_DEVC'))
  CREATE INDEX [IX_INVT_DEVC_PurchaseId] ON [INVT_DEVC] ([PurchaseId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_INVT_DEVC_SaleId' AND [object_id] = OBJECT_ID('INVT_DEVC'))
  CREATE INDEX [IX_INVT_DEVC_SaleId] ON [INVT_DEVC] ([SaleId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_INVT_DEVC_TenantId_Imei' AND [object_id] = OBJECT_ID('INVT_DEVC'))
  CREATE INDEX [IX_INVT_DEVC_TenantId_Imei] ON [INVT_DEVC] ([TenantId], [Imei]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = 'IX_INVT_DEVC_TenantId_SerialNumber' AND [object_id] = OBJECT_ID('INVT_DEVC'))
  CREATE INDEX [IX_INVT_DEVC_TenantId_SerialNumber] ON [INVT_DEVC] ([TenantId], [SerialNumber]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_INVT_DEVC_Status')
  ALTER TABLE [INVT_DEVC] ADD CONSTRAINT [CK_INVT_DEVC_Status] CHECK ([Status] IN ('InStock', 'Sold', 'Returned'));
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_INVT_DEVC_Cost')
  ALTER TABLE [INVT_DEVC] ADD CONSTRAINT [CK_INVT_DEVC_Cost] CHECK ([PurchaseCost] >= 0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_INVT_PPRC_Price')
  ALTER TABLE [INVT_PPRC] ADD CONSTRAINT [CK_INVT_PPRC_Price] CHECK ([PurchasePrice] >= 0);
GO

-- every product has its purchase price: the ones without get their sale price (not entered yet: UpdatedBy = 'system')
INSERT INTO [INVT_PPRC] ([TenantId], [ProductId], [PurchasePrice], [UpdatedAt], [UpdatedBy])
SELECT p.[TenantId], p.[Id], CASE WHEN p.[Price] > 0 THEN p.[Price] ELSE 0 END, SYSUTCDATETIME(), 'system'
FROM [INVT_PROD] p
WHERE NOT EXISTS (SELECT 1 FROM [INVT_PPRC] x WHERE x.[TenantId] = p.[TenantId] AND x.[ProductId] = p.[Id]);
GO
