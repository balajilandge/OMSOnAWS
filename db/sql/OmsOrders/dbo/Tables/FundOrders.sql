CREATE TABLE [dbo].[FundOrders] (
    [Id]           INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]     NVARCHAR (8)    NOT NULL,
    [CustomerId]   INT             NOT NULL,
    [FundId]       INT             NOT NULL,
    [Side]         NVARCHAR (20)   NOT NULL,
    [Amount]       DECIMAL (18, 2) NULL,
    [Units]        DECIMAL (18, 4) NULL,
    [Nav]          DECIMAL (18, 4) NULL,
    [Status]       NVARCHAR (20)   NOT NULL,
    [StatusReason] NVARCHAR (500)  NULL,
    [CreatedAt]    DATETIME2 (7)   NOT NULL,
    [ExecutedAt]   DATETIME2 (7)   NULL,
    CONSTRAINT [PK_FundOrders] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_FundOrders_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[Customers] ([Id]),
    CONSTRAINT [FK_FundOrders_Funds_FundId] FOREIGN KEY ([FundId]) REFERENCES [dbo].[Funds] ([Id])
);


GO

CREATE NONCLUSTERED INDEX [IX_FundOrders_TenantId_Status]
    ON [dbo].[FundOrders]([TenantId] ASC, [Status] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_FundOrders_FundId]
    ON [dbo].[FundOrders]([FundId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_FundOrders_TenantId]
    ON [dbo].[FundOrders]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_FundOrders_CustomerId]
    ON [dbo].[FundOrders]([CustomerId] ASC);


GO

