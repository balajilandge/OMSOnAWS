CREATE TABLE [dbo].[JobRuns] (
    [Id]             INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]       NVARCHAR (8)    NOT NULL,
    [JobName]        NVARCHAR (50)   NOT NULL,
    [StartedAt]      DATETIME2 (7)   NOT NULL,
    [FinishedAt]     DATETIME2 (7)   NULL,
    [Status]         NVARCHAR (20)   NOT NULL,
    [ItemsProcessed] INT             NOT NULL,
    [Message]        NVARCHAR (2000) NULL,
    CONSTRAINT [PK_JobRuns] PRIMARY KEY CLUSTERED ([Id] ASC)
);


GO

CREATE NONCLUSTERED INDEX [IX_JobRuns_TenantId_StartedAt]
    ON [dbo].[JobRuns]([TenantId] ASC, [StartedAt] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_JobRuns_TenantId]
    ON [dbo].[JobRuns]([TenantId] ASC);


GO

