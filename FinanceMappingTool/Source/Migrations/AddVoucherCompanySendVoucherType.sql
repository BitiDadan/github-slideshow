-- 在目标数据库中单独执行；程序不自动执行表结构变更。
-- 新插入记录省略该列时默认0，允许NULL；不回填或改写现有记录。
IF OBJECT_ID(N'dbo.VoucherCompanyRelation', N'U') IS NULL
BEGIN
    THROW 50010, N'找不到dbo.VoucherCompanyRelation，请先确认目标数据库和表结构。', 1;
END;

IF COL_LENGTH(N'dbo.VoucherCompanyRelation', N'SendVoucherType') IS NULL
BEGIN
    ALTER TABLE [dbo].[VoucherCompanyRelation]
        ADD [SendVoucherType] tinyint NULL DEFAULT (0);
END;
GO
