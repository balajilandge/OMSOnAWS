CREATE TABLE [dbo].[OtpChallenges] (
    [Id]             UNIQUEIDENTIFIER NOT NULL,
    [TenantId]       NVARCHAR (8)     NOT NULL,
    [UserId]         INT              NOT NULL,
    [Purpose]        NVARCHAR (20)    NOT NULL,
    [CodeHash]       NVARCHAR (100)   NOT NULL,
    [ExpiresAt]      DATETIME2 (7)    NOT NULL,
    [FailedAttempts] INT              NOT NULL,
    [Resends]        INT              NOT NULL,
    [LastSentAt]     DATETIME2 (7)    NOT NULL,
    [ConsumedAt]     DATETIME2 (7)    NULL,
    [CreatedAt]      DATETIME2 (7)    NOT NULL,
    CONSTRAINT [PK_OtpChallenges] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_OtpChallenges_TenantId_UserId_CreatedAt]
    ON [dbo].[OtpChallenges]([TenantId] ASC, [UserId] ASC, [CreatedAt] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_OtpChallenges_TenantId]
    ON [dbo].[OtpChallenges]([TenantId] ASC);


GO

