CREATE TABLE [dbo].[CashAccounts] (
    [Id]           INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]     NVARCHAR (8)    NOT NULL,
    [CustomerId]   INT             NOT NULL,
    [CustomerName] NVARCHAR (200)  NOT NULL,
    [Currency]     NVARCHAR (3)    NOT NULL,
    [Balance]      DECIMAL (18, 2) NOT NULL,
    [Reserved]     DECIMAL (18, 2) NOT NULL,
    [OpenedAt]     DATETIME2 (7)   NOT NULL,
    [RowVersion]   ROWVERSION      NOT NULL,
    CONSTRAINT [PK_CashAccounts] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_CashAccounts_TenantId]
    ON [dbo].[CashAccounts]([TenantId] ASC);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_CashAccounts_TenantId_CustomerId]
    ON [dbo].[CashAccounts]([TenantId] ASC, [CustomerId] ASC);


GO

