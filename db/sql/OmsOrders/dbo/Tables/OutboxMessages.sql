CREATE TABLE [dbo].[OutboxMessages] (
    [Id]          BIGINT           IDENTITY (1, 1) NOT NULL,
    [MessageId]   UNIQUEIDENTIFIER NOT NULL,
    [Type]        NVARCHAR (100)   NOT NULL,
    [Tenant]      NVARCHAR (8)     NOT NULL,
    [Payload]     NVARCHAR (MAX)   NOT NULL,
    [OccurredAt]  DATETIME2 (7)    NOT NULL,
    [SentAt]      DATETIME2 (7)    NULL,
    [Attempts]    INT              NOT NULL,
    [LastError]   NVARCHAR (1000)  NULL,
    [TraceParent] NVARCHAR (64)    NULL,
    CONSTRAINT [PK_OutboxMessages] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_OutboxMessages_MessageId]
    ON [dbo].[OutboxMessages]([MessageId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_OutboxMessages_SentAt_Id]
    ON [dbo].[OutboxMessages]([SentAt] ASC, [Id] ASC);


GO

