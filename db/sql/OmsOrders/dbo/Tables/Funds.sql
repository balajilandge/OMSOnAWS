CREATE TABLE [dbo].[Funds] (
    [Id]            INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)    NOT NULL,
    [Code]          NVARCHAR (20)   NOT NULL,
    [Name]          NVARCHAR (256)  NOT NULL,
    [Category]      NVARCHAR (256)  NOT NULL,
    [Currency]      NVARCHAR (3)    NOT NULL,
    [Nav]           DECIMAL (18, 4) NOT NULL,
    [NavDate]       DATE            NOT NULL,
    [MinInvestment] DECIMAL (18, 2) NOT NULL,
    [IsActive]      BIT             NOT NULL,
    CONSTRAINT [PK_Funds] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_Funds_TenantId_Code]
    ON [dbo].[Funds]([TenantId] ASC, [Code] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_Funds_TenantId]
    ON [dbo].[Funds]([TenantId] ASC);


GO

