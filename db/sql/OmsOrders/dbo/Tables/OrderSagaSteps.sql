CREATE TABLE [dbo].[OrderSagaSteps] (
    [Id]       BIGINT           IDENTITY (1, 1) NOT NULL,
    [TenantId] NVARCHAR (8)     NOT NULL,
    [SagaId]   UNIQUEIDENTIFIER NOT NULL,
    [At]       DATETIME2 (7)    NOT NULL,
    [Step]     NVARCHAR (50)    NOT NULL,
    [Detail]   NVARCHAR (500)   NULL,
    CONSTRAINT [PK_OrderSagaSteps] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_OrderSagaSteps_OrderSagas_SagaId] FOREIGN KEY ([SagaId]) REFERENCES [dbo].[OrderSagas] ([Id]) ON DELETE CASCADE
);


GO

CREATE NONCLUSTERED INDEX [IX_OrderSagaSteps_TenantId]
    ON [dbo].[OrderSagaSteps]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_OrderSagaSteps_SagaId]
    ON [dbo].[OrderSagaSteps]([SagaId] ASC);


GO

