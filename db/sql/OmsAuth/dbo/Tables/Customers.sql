CREATE TABLE [dbo].[Customers] (
    [Id]        INT            IDENTITY (1, 1) NOT NULL,
    [TenantId]  NVARCHAR (8)   NOT NULL,
    [FullName]  NVARCHAR (256) NOT NULL,
    [Email]     NVARCHAR (256) NOT NULL,
    [Phone]     NVARCHAR (50)  NULL,
    [KycStatus] NVARCHAR (20)  NOT NULL,
    [CreatedAt] DATETIME2 (7)  NOT NULL,
    CONSTRAINT [PK_Customers] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_Customers_TenantId]
    ON [dbo].[Customers]([TenantId] ASC);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_Customers_TenantId_Email]
    ON [dbo].[Customers]([TenantId] ASC, [Email] ASC);


GO

