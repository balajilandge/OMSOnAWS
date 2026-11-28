CREATE TABLE [dbo].[Reservations] (
    [Id]            INT              IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)     NOT NULL,
    [OrderId]       INT              NOT NULL,
    [OrderNumber]   NVARCHAR (20)    NOT NULL,
    [CustomerId]    INT              NOT NULL,
    [CashAccountId] INT              NULL,
    [Amount]        DECIMAL (18, 2)  NOT NULL,
    [Status]        NVARCHAR (20)    NOT NULL,
    [CreatedAt]     DATETIME2 (7)    NOT NULL,
    [ClosedAt]      DATETIME2 (7)    NULL,
    [Reason]        NVARCHAR (500)   NULL,
    [SagaId]        UNIQUEIDENTIFIER NULL,
    [Side]          NVARCHAR (20)    DEFAULT (N'Buy') NOT NULL,
    CONSTRAINT [PK_Reservations] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_Reservations_TenantId]
    ON [dbo].[Reservations]([TenantId] ASC);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_Reservations_TenantId_OrderId]
    ON [dbo].[Reservations]([TenantId] ASC, [OrderId] ASC);


GO

