CREATE TABLE [dbo].[Customers] (
    [Id]         INT            NOT NULL,
    [TenantId]   NVARCHAR (8)   NOT NULL,
    [FullName]   NVARCHAR (200) NOT NULL,
    [ApprovedAt] DATETIME2 (7)  NOT NULL,
    CONSTRAINT [PK_Customers] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_Customers_TenantId]
    ON [dbo].[Customers]([TenantId] ASC);


GO

