CREATE TABLE [dbo].[CashTransactions] (
    [Id]            BIGINT          IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)    NOT NULL,
    [CashAccountId] INT             NOT NULL,
    [Type]          NVARCHAR (20)   NOT NULL,
    [Amount]        DECIMAL (18, 2) NOT NULL,
    [BalanceAfter]  DECIMAL (18, 2) NOT NULL,
    [Reference]     NVARCHAR (256)  NOT NULL,
    [CreatedAt]     DATETIME2 (7)   NOT NULL,
    CONSTRAINT [PK_CashTransactions] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_CashTransactions_CashAccounts_CashAccountId] FOREIGN KEY ([CashAccountId]) REFERENCES [dbo].[CashAccounts] ([Id]) ON DELETE CASCADE
);


GO

CREATE NONCLUSTERED INDEX [IX_CashTransactions_TenantId]
    ON [dbo].[CashTransactions]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_CashTransactions_CashAccountId_CreatedAt]
    ON [dbo].[CashTransactions]([CashAccountId] ASC, [CreatedAt] ASC);


GO

