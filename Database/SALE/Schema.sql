-- ============================================================================================================
-- SALE module: what EF's EnsureCreated does not add to a database that already exists.
--
--   SALE_QDRF   quotation drafts: a quotation saved as a draft (e.g. one floor of a house) with a name and no
--               quotation number; several drafts are merged into one final quotation (Models/SALE/QuotationDraft.cs)
--
-- Run on start by Data/DatabaseSetup.cs; safe to rerun. Needs SYST_PROC_ADCL (SYST/Procedures.sql).
-- ============================================================================================================

CREATE TABLE IF NOT EXISTS `SALE_QDRF` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `TenantId` int NOT NULL,
  `Name` varchar(200) NOT NULL,
  `CustomerId` int NULL,
  `CustomerName` varchar(100) NOT NULL,
  `GrandTotal` decimal(18,2) NOT NULL DEFAULT 0,
  `ItemCount` int NOT NULL DEFAULT 0,
  `Payload` longtext NOT NULL,
  `Status` varchar(20) NOT NULL DEFAULT 'Open',
  `MergedIntoQuotationId` int NULL,
  `MergedInto` varchar(200) NULL,
  `MergedAt` datetime(6) NULL,
  `CreatedById` int NULL,
  `CreatedByName` varchar(150) NULL,
  `CreatedAt` datetime(6) NOT NULL,
  `UpdatedAt` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL DEFAULT 0,
  `DeletedAt` datetime(6) NULL,
  `DeletedBy` varchar(150) NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_QuotationDrafts_TenantId_Status` (`TenantId`, `Status`)
) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;

CALL SYST_PROC_ADCL('SALE_QDRF', 'IsDeleted', '`IsDeleted` tinyint(1) NOT NULL DEFAULT 0');
CALL SYST_PROC_ADCL('SALE_QDRF', 'DeletedAt', '`DeletedAt` datetime(6) NULL');
CALL SYST_PROC_ADCL('SALE_QDRF', 'DeletedBy', '`DeletedBy` varchar(150) NULL');
