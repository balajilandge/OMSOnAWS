CREATE TABLE [dbo].[ProcessedMessages] (
    [MessageId]   UNIQUEIDENTIFIER NOT NULL,
    [Type]        NVARCHAR (100)   NOT NULL,
    [ProcessedAt] DATETIME2 (7)    NOT NULL,
    CONSTRAINT [PK_ProcessedMessages] PRIMARY KEY CLUSTERED ([MessageId] ASC)
);


GO

