-- ============================================================================================================
-- Quotation drafts (Sales > Quotations > Draft Quotations): one new table, nothing existing is changed. Safe to rerun.
-- The same statements are in Database/SALE/Schema.sql, which the backend runs on start; this file applies them
-- to a live database before the new backend is deployed. Needs SYST_PROC_ADCL (already there).
-- Rollback (only while the table is empty): DROP TABLE `SALE_QDRF`;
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
