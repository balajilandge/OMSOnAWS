CREATE TABLE [dbo].[CashRequests] (
    [Id]            INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)    NOT NULL,
    [CashAccountId] INT             NOT NULL,
    [Type]          NVARCHAR (20)   NOT NULL,
    [Amount]        DECIMAL (18, 2) NOT NULL,
    [Status]        NVARCHAR (20)   NOT NULL,
    [BankReference] NVARCHAR (256)  NULL,
    [Iban]          NVARCHAR (34)   NULL,
    [Notes]         NVARCHAR (256)  NULL,
    [CreatedAt]     DATETIME2 (7)   NOT NULL,
    [ProcessedAt]   DATETIME2 (7)   NULL,
    CONSTRAINT [PK_CashRequests] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_CashRequests_CashAccounts_CashAccountId] FOREIGN KEY ([CashAccountId]) REFERENCES [dbo].[CashAccounts] ([Id]) ON DELETE CASCADE
);


GO

CREATE NONCLUSTERED INDEX [IX_CashRequests_CashAccountId]
    ON [dbo].[CashRequests]([CashAccountId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_CashRequests_TenantId]
    ON [dbo].[CashRequests]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_CashRequests_TenantId_Type_Status]
    ON [dbo].[CashRequests]([TenantId] ASC, [Type] ASC, [Status] ASC);


GO

