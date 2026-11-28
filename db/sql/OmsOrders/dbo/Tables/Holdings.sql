CREATE TABLE [dbo].[Holdings] (
    [Id]         INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]   NVARCHAR (8)    NOT NULL,
    [CustomerId] INT             NOT NULL,
    [FundId]     INT             NOT NULL,
    [Units]      DECIMAL (18, 4) NOT NULL,
    [RowVersion] ROWVERSION      NOT NULL,
    CONSTRAINT [PK_Holdings] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_Holdings_Funds_FundId] FOREIGN KEY ([FundId]) REFERENCES [dbo].[Funds] ([Id])
);


GO

CREATE NONCLUSTERED INDEX [IX_Holdings_FundId]
    ON [dbo].[Holdings]([FundId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_Holdings_TenantId]
    ON [dbo].[Holdings]([TenantId] ASC);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_Holdings_TenantId_CustomerId_FundId]
    ON [dbo].[Holdings]([TenantId] ASC, [CustomerId] ASC, [FundId] ASC);


GO

