CREATE TABLE [dbo].[OrderSagas] (
    [Id]           UNIQUEIDENTIFIER NOT NULL,
    [TenantId]     NVARCHAR (8)     NOT NULL,
    [OrderId]      INT              NOT NULL,
    [OrderNumber]  NVARCHAR (20)    NOT NULL,
    [CustomerId]   INT              NOT NULL,
    [Side]         NVARCHAR (20)    NOT NULL,
    [Amount]       DECIMAL (18, 2)  NULL,
    [State]        NVARCHAR (20)    NOT NULL,
    [AfterRelease] NVARCHAR (20)    NULL,
    [Attempts]     INT              NOT NULL,
    [DeadlineAt]   DATETIME2 (7)    NULL,
    [LastError]    NVARCHAR (500)   NULL,
    [CreatedAt]    DATETIME2 (7)    NOT NULL,
    [UpdatedAt]    DATETIME2 (7)    NOT NULL,
    [CompletedAt]  DATETIME2 (7)    NULL,
    CONSTRAINT [PK_OrderSagas] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_OrderSagas_TenantId_DeadlineAt]
    ON [dbo].[OrderSagas]([TenantId] ASC, [DeadlineAt] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_OrderSagas_TenantId]
    ON [dbo].[OrderSagas]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_OrderSagas_TenantId_State]
    ON [dbo].[OrderSagas]([TenantId] ASC, [State] ASC);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_OrderSagas_TenantId_OrderId]
    ON [dbo].[OrderSagas]([TenantId] ASC, [OrderId] ASC);


GO

