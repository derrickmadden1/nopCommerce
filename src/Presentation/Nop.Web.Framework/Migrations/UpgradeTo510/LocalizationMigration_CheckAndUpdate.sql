/*
    nopCommerce 5.10 Localization Migration - Check & Update Script (SQL Server / T-SQL)
    Source: Presentation/Nop.Web.Framework/Migrations/UpgradeTo510/LocalizationMigration.cs
    Migration Attribute: [NopUpdateMigration("2026-11-02 15:00:00", "5.10", UpdateMigrationType.Localization)]
    Migration Version:   639292284000000010
    Description:         nopCommerce version 5.10. Update Localization

    Usage:
      1. Run as-is (@DryRun = 1) to inspect migration status and see which resources are MISSING or DIFFERENT.
      2. Review the results.
      3. Set @DryRun = 0 and run again to apply the changes.
      4. After applying changes, clear the cache in nopCommerce Admin (or restart the app) so updated
         LocaleStringResource values take effect.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

-- ============================================================================
-- Configuration
-- ============================================================================
DECLARE @DryRun                 BIT = 1;    -- 1 = Check only (no changes), 0 = Apply INSERT/UPDATE
DECLARE @LanguageId             INT = NULL; -- NULL = auto-select first 'en' language (or all if no 'en'), matching nopCommerce; or set a specific Language.Id
DECLARE @OverwriteDifferent     BIT = 1;    -- 1 = update existing resources with different values (matches migration), 0 = insert missing only (preserve custom edits)
DECLARE @RecordMigrationVersion BIT = 0;    -- 1 = also insert MigrationVersionInfo row when @DryRun = 0 (if not already present)

DECLARE @MigrationVersion     BIGINT        = 639292284000000010;
DECLARE @MigrationDescription NVARCHAR(MAX) = N'nopCommerce version 5.10. Update Localization';

-- ============================================================================
-- 1. Check MigrationVersionInfo
-- ============================================================================
SELECT
    [Version],
    [AppliedOn],
    [Description]
FROM [MigrationVersionInfo]
WHERE [Version] = @MigrationVersion
   OR [Description] LIKE N'%5.10%Localization%';

-- ============================================================================
-- 2. Resolve target language(s) (mirrors MigrationExtensions.AddOrUpdateLocaleResource)
-- ============================================================================
DECLARE @TargetLanguages TABLE
(
    Id            INT           NOT NULL PRIMARY KEY,
    Name          NVARCHAR(100) NOT NULL,
    UniqueSeoCode NVARCHAR(2)   NULL
);

IF @LanguageId IS NOT NULL
BEGIN
    INSERT INTO @TargetLanguages (Id, Name, UniqueSeoCode)
    SELECT Id, Name, UniqueSeoCode
    FROM [Language]
    WHERE Id = @LanguageId;
END
ELSE
BEGIN
    IF EXISTS (SELECT 1 FROM [Language] WHERE UniqueSeoCode = N'en')
    BEGIN
        INSERT INTO @TargetLanguages (Id, Name, UniqueSeoCode)
        SELECT TOP (1) Id, Name, UniqueSeoCode
        FROM [Language]
        WHERE UniqueSeoCode = N'en'
        ORDER BY DisplayOrder, Id;
    END
    ELSE
    BEGIN
        INSERT INTO @TargetLanguages (Id, Name, UniqueSeoCode)
        SELECT Id, Name, UniqueSeoCode
        FROM [Language];
    END
END

IF NOT EXISTS (SELECT 1 FROM @TargetLanguages)
BEGIN
    RAISERROR(N'No target language found. Check @LanguageId or the [Language] table.', 16, 1);
    RETURN;
END

SELECT
    Id AS TargetLanguageId,
    Name AS LanguageName,
    UniqueSeoCode
FROM @TargetLanguages;

-- ============================================================================
-- 3. Expected resource strings from UpgradeTo510\LocalizationMigration.cs (109 total)
--    ResourceName is stored trimmed and lowercased, matching nopCommerce.
-- ============================================================================
DECLARE @ExpectedResources TABLE
(
    ResourceName  NVARCHAR(200) NOT NULL PRIMARY KEY,
    ResourceValue NVARCHAR(MAX) NOT NULL
);

INSERT INTO @ExpectedResources (ResourceName, ResourceValue)
VALUES
    (N'order.shipments.trackingnumber.notyet', N'Tracking details are being prepared. Please revisit this link shortly.'),
    (N'admin.configuration.settings.affiliate', N'Affiliate settings'),
    (N'enums.nop.core.domain.affiliates.affiliatestoragestrategytype.nooverwrites', N'No overwrites'),
    (N'enums.nop.core.domain.affiliates.affiliatestoragestrategytype.alwaysoverwrite', N'Always overwrite'),
    (N'enums.nop.core.domain.affiliates.affiliatestoragestrategytype.overwriteafterorder', N'Overwrite after order'),
    (N'admin.configuration.settings.affiliate.blocktitle.common', N'Common'),
    (N'admin.configuration.settings.affiliate.affiliatestoragestrategy', N'Affiliate storage strategy'),
    (N'admin.configuration.settings.affiliate.affiliatestoragestrategy.hint', N'Select the affiliate storage strategy.'),
    (N'admin.configuration.settings.affiliate.allowcustomerstoapplyforaffiliateaccount', N'Allow customers to apply affiliate account'),
    (N'admin.configuration.settings.affiliate.allowcustomerstoapplyforaffiliateaccount.hint', N'Check to allow customers users to fill a form to become an affiliate partner. Then a store owner will have to manually approve it.'),
    (N'admin.configuration.settings.affiliate.commissionamount', N'Commission amount'),
    (N'admin.configuration.settings.affiliate.commissionamount.hint', N'Set the default commission amount.'),
    (N'admin.configuration.settings.affiliate.commissionpercentage', N'Commission percentage'),
    (N'admin.configuration.settings.affiliate.commissionpercentage.hint', N'Set the default commission percentage.'),
    (N'admin.configuration.settings.affiliate.holdingperiodindays', N'Holding period in days'),
    (N'admin.configuration.settings.affiliate.holdingperiodindays.hint', N'Set the holding period in days; use 0 to disable the holding period.'),
    (N'admin.configuration.settings.affiliate.usedefaultcommissionifnotsetoncatalog', N'Use default commission if not set on catalog'),
    (N'admin.configuration.settings.affiliate.usedefaultcommissionifnotsetoncatalog.hint', N'Check to use the default commission if not set on catalog.'),
    (N'admin.configuration.settings.affiliate.usepercentage', N'Use percentage'),
    (N'admin.configuration.settings.affiliate.usepercentage.hint', N'Check to use percentage instead of amount for default commission.'),
    (N'affiliate.applyaccount.alreadyapplied', N'You already applied for a affiliate account. Please register as a new customer in order to apply for one more affiliate account.'),
    (N'affiliate.applyaccount.friendlyurlname', N'Friendly URL name'),
    (N'affiliate.applyaccount.friendlyurlname.placeholder', N'Enter a friendly name for your affiliate URL'),
    (N'affiliate.applyaccount.existingaddresses', N'Address'),
    (N'affiliate.applyaccount.selectaddress.error', N'Please select an address. If you don''t have an address, please add one first.'),
    (N'affiliate.applyaccount.submitted', N'Your application has been submitted successfully. You will be notified via email once your application is reviewed.'),
    (N'affiliate.applyaccount.button', N'Submit'),
    (N'affiliate.applyaccount.fields.friendlyurlname.required', N'Friendly URL name is required.'),
    (N'affiliate.applyaccount.fields.friendlyurlname.unique', N'Friendly URL name must be unique.'),
    (N'affiliate.applyaccount.fields.friendlyurlname.length', N'Friendly URL name must be between 3 and 100 characters long.'),
    (N'pagetitle.affiliate.apply', N'Apply for Affiliate Account'),
    (N'admin.configuration.settings.generalcommon.captchashowonapplyaffiliatepage', N'Show on apply for affiliate account page'),
    (N'admin.configuration.settings.generalcommon.captchashowonapplyaffiliatepage.hint', N'Check to show CAPTCHA on apply for affiliate account page.'),
    (N'admin.configuration.settings.producteditor.affiliate', N'Affiliate commission'),
    (N'admin.configuration.settings.affiliate.customeraffiliatepagesize', N'Page size'),
    (N'admin.configuration.settings.affiliate.customeraffiliatepagesize.hint', N'Set the page size for customer affiliates e.g. ''4'' affiliates per page.'),
    (N'enums.nop.core.domain.affiliates.commissionstatus.pending', N'Pending'),
    (N'enums.nop.core.domain.affiliates.commissionstatus.paid', N'Paid'),
    (N'admin.affiliates.associatedcustomer.choose', N'Choose the customer to associate with this affiliate'),
    (N'pagetitle.affiliateinfo', N'Affiliate Info'),
    (N'admin.catalog.products.specifyaffiliatecommission', N'Specify affiliate commission'),
    (N'admin.catalog.products.specifyaffiliatecommission.hint', N'Check to specify affiliate commission for this product.'),
    (N'admin.catalog.products.affiliatecommissionamount', N'Commission amount'),
    (N'admin.catalog.products.affiliatecommissionamount.hint', N'Enter the affiliate commission amount.'),
    (N'admin.catalog.products.affiliatecommissionpercentage', N'Commission percentage'),
    (N'admin.catalog.products.affiliatecommissionpercentage.hint', N'Enter the affiliate commission percentage'),
    (N'admin.catalog.products.affiliateusepercentage', N'Use percentage'),
    (N'admin.catalog.products.affiliateusepercentage.hint', N'Check to use percentage instead of amount for affiliate commission.'),
    (N'admin.catalog.products.affiliate', N'Affiliate commission'),
    (N'account.affiliates', N'Affiliates'),
    (N'account.affiliates.period', N'Reports from'),
    (N'account.affiliates.status', N'Affiliate status'),
    (N'account.affiliates.status.active', N'Active'),
    (N'account.affiliates.status.disabled', N'Disabled'),
    (N'account.affiliates.totalaffiliatedcustomers', N'Total number of affiliated customers'),
    (N'account.affiliates.totalorders', N'Total number of orders'),
    (N'account.affiliates.orders.createdon', N'Created on'),
    (N'account.affiliates.orders.affiliatecommission', N'Commission'),
    (N'account.affiliates.orders.commissionstatus', N'Commission status'),
    (N'account.affiliates.orders.commissionstatus.holding', N'Holding'),
    (N'account.affiliates.orders.commissionpaidon', N'Paid on'),
    (N'account.affiliates.totalcommission', N'Total commission'),
    (N'account.affiliates.paidcommission', N'Paid commission'),
    (N'admin.affiliates.orders.affiliatecommission', N'Commission'),
    (N'admin.affiliates.orders.commissionstatus', N'Commission status'),
    (N'admin.affiliates.orders.commissionpaidon', N'Paid on'),
    (N'admin.affiliates.orders.markpaid', N'Mark as paid'),
    (N'admin.affiliates.commissions', N'Affiliate commissions'),
    (N'admin.affiliates.commissions.startdate', N'Start date'),
    (N'admin.affiliates.commissions.startdate.hint', N'The start date for the search.'),
    (N'admin.affiliates.commissions.enddate', N'End date'),
    (N'admin.affiliates.commissions.enddate.hint', N'The end date for the search.'),
    (N'admin.affiliates.commissions.commissionstatus', N'Commission status'),
    (N'admin.affiliates.commissions.commissionstatus.hint', N'Commission status for the search.'),
    (N'admin.affiliates.commission.commissionid', N'#'),
    (N'admin.affiliates.commission.commissionstatus', N'Commission status'),
    (N'admin.affiliates.commission.commissionstatus.hint', N'The commission status.'),
    (N'admin.affiliates.commission.paidon', N'Paid on'),
    (N'admin.affiliates.commission.paidon.hint', N'The date when the commission was paid.'),
    (N'admin.affiliates.commission.createon', N'Create on'),
    (N'admin.affiliates.commission.createon.hint', N'The date when the commission was created.'),
    (N'admin.affiliates.commission.totalcommissionamount', N'Total commission amount'),
    (N'admin.affiliates.commission.totalcommissionamount.hint', N'The total amount of commission for the orders.'),
    (N'admin.affiliates.commission.admincomment', N'Admin comment'),
    (N'admin.affiliates.commission.admincomment.hint', N'Admin comment. For internal use.'),
    (N'admin.affiliates.commission.addnew', N'Add new affiliate commission'),
    (N'admin.affiliates.commission.edit', N'Edit affiliate commission'),
    (N'admin.affiliates.commission.createorupdate.backtoaffiliate', N'Back to affiliate page'),
    (N'admin.affiliates.commission.createorupdate.availableorders', N'List of available orders to add into the commission'),
    (N'admin.affiliates.commission.createorupdate.includedorders', N'List of orders which included into the commission'),
    (N'admin.affiliates.commission.addselectedorders', N'Add selected'),
    (N'admin.affiliates.commission.saveforedit', N'Save commission before edit'),
    (N'admin.affiliates.commission.selectorders', N'Select orders'),
    (N'admin.affiliates.commission.removeorderfromcommission', N'Remove order'),
    (N'admin.affiliates.fields.associatedcustomerid', N'Associated Customer'),
    (N'admin.affiliates.fields.associatedcustomerid.hint', N'Select the customer associated with this affiliate.'),
    (N'admin.affiliates.fields.associatedcustomerid.choose', N'Choose customer'),
    (N'admin.affiliates.fields.associatedcustomerid.remove', N'Remove customer'),
    (N'literals.nop.core.http.noproutenames.general.applyaffiliateaccount', N'Apply for affiliate account'),
    (N'activitylog.deleteaffiliatecommission', N'Deleted an affiliate commission (ID = {0})'),
    (N'activitylog.editaffiliatecommission', N'Edited an affiliate commission (ID = {0})'),
    (N'activitylog.addnewaffiliatecommission', N'Added a new affiliate commission (ID = {0})'),
    (N'admin.contentmanagement.messagetemplates.description.affiliateaccountactive.customernotification', N'This message template is used when a new affiliate account is activated. The message is received by a customer.'),
    (N'admin.contentmanagement.messagetemplates.description.affiliateaccountapply.storeownernotification', N'This message template is used when a new affiliate account is applied for. The message is received by a store owner.'),
    (N'affiliate.applyaccount.friendlyurlname.required', N'Friendly URL name is required.'),
    (N'admin.affiliates.fields.createdon', N'Creates on'),
    (N'admin.affiliates.fields.createdon.hint', N'The date and time when the affiliate was created.'),
    (N'admin.configuration.settings.affiliate.paycommissionfordiscountedorder', N'Pay commission for discounted order'),
    (N'admin.configuration.settings.affiliate.paycommissionfordiscountedorder.hint', N'Check this option if affiliate commissions should be paid on discounted purchases.');

-- ============================================================================
-- 4. Compare current DB state against expected resources
-- ============================================================================
;WITH Comparison AS
(
    SELECT
        tl.Id            AS LanguageId,
        tl.Name          AS LanguageName,
        e.ResourceName   AS ExpectedName,
        e.ResourceValue  AS ExpectedValue,
        lsr.Id           AS ExistingId,
        lsr.ResourceName AS ExistingName,
        lsr.ResourceValue AS CurrentValue,
        CASE
            WHEN lsr.Id IS NULL THEN N'MISSING'
            WHEN CAST(lsr.ResourceValue AS VARBINARY(MAX)) <> CAST(e.ResourceValue AS VARBINARY(MAX)) THEN N'DIFFERENT'
            ELSE N'OK'
        END AS [Status]
    FROM @TargetLanguages tl
    CROSS JOIN @ExpectedResources e
    LEFT JOIN [LocaleStringResource] lsr
        ON lsr.LanguageId = tl.Id
       AND LOWER(LTRIM(RTRIM(lsr.ResourceName))) = e.ResourceName
)
SELECT
    LanguageId,
    LanguageName,
    COUNT(*) AS TotalChecked,
    SUM(CASE WHEN [Status] = N'OK'        THEN 1 ELSE 0 END) AS OkCount,
    SUM(CASE WHEN [Status] = N'MISSING'   THEN 1 ELSE 0 END) AS MissingCount,
    SUM(CASE WHEN [Status] = N'DIFFERENT' THEN 1 ELSE 0 END) AS DifferentCount
FROM Comparison
GROUP BY LanguageId, LanguageName
ORDER BY LanguageId;

-- Detailed diff (only MISSING and DIFFERENT rows)
;WITH Comparison AS
(
    SELECT
        tl.Id             AS LanguageId,
        tl.Name           AS LanguageName,
        e.ResourceName    AS ResourceName,
        lsr.ResourceValue AS CurrentValue,
        e.ResourceValue   AS ExpectedValue,
        CASE
            WHEN lsr.Id IS NULL THEN N'MISSING'
            WHEN CAST(lsr.ResourceValue AS VARBINARY(MAX)) <> CAST(e.ResourceValue AS VARBINARY(MAX)) THEN N'DIFFERENT'
            ELSE N'OK'
        END AS [Status]
    FROM @TargetLanguages tl
    CROSS JOIN @ExpectedResources e
    LEFT JOIN [LocaleStringResource] lsr
        ON lsr.LanguageId = tl.Id
       AND LOWER(LTRIM(RTRIM(lsr.ResourceName))) = e.ResourceName
)
SELECT
    [Status],
    LanguageId,
    LanguageName,
    ResourceName,
    CurrentValue,
    ExpectedValue
FROM Comparison
WHERE [Status] <> N'OK'
ORDER BY LanguageId, [Status], ResourceName;

-- ============================================================================
-- 5. Apply changes (only when @DryRun = 0)
-- ============================================================================
IF @DryRun = 1
BEGIN
    PRINT N'DRY RUN ONLY - No changes were made. Set @DryRun = 0 to apply INSERT/UPDATE.';
    RETURN;
END

DECLARE @UpdatedCount INT = 0;
DECLARE @InsertedCount INT = 0;

BEGIN TRY
    BEGIN TRANSACTION;

    IF @OverwriteDifferent = 1
    BEGIN
        UPDATE lsr
        SET lsr.ResourceValue = e.ResourceValue
        FROM [LocaleStringResource] lsr
        INNER JOIN @TargetLanguages tl
            ON tl.Id = lsr.LanguageId
        INNER JOIN @ExpectedResources e
            ON LOWER(LTRIM(RTRIM(lsr.ResourceName))) = e.ResourceName
        WHERE CAST(lsr.ResourceValue AS VARBINARY(MAX)) <> CAST(e.ResourceValue AS VARBINARY(MAX));

        SET @UpdatedCount = @@ROWCOUNT;
    END

    INSERT INTO [LocaleStringResource] (LanguageId, ResourceName, ResourceValue)
    SELECT
        tl.Id,
        e.ResourceName,
        e.ResourceValue
    FROM @TargetLanguages tl
    CROSS JOIN @ExpectedResources e
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM [LocaleStringResource] lsr
        WHERE lsr.LanguageId = tl.Id
          AND LOWER(LTRIM(RTRIM(lsr.ResourceName))) = e.ResourceName
    );

    SET @InsertedCount = @@ROWCOUNT;

    IF @RecordMigrationVersion = 1
       AND NOT EXISTS (SELECT 1 FROM [MigrationVersionInfo] WHERE [Version] = @MigrationVersion)
    BEGIN
        INSERT INTO [MigrationVersionInfo] ([Version], [AppliedOn], [Description])
        VALUES (@MigrationVersion, GETUTCDATE(), @MigrationDescription);
    END

    COMMIT TRANSACTION;

    PRINT CONCAT(N'Applied 5.10 localization changes: ', @InsertedCount, N' inserted, ', @UpdatedCount, N' updated.');
    PRINT N'Reminder: Clear cache in nopCommerce Admin (or restart the site) so cached resource strings reload.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;
