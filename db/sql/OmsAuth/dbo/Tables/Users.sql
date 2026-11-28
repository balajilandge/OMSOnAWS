CREATE TABLE [dbo].[Users] (
    [Id]            INT            IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)   NOT NULL,
    [Email]         NVARCHAR (256) NOT NULL,
    [PasswordHash]  NVARCHAR (200) NOT NULL,
    [FullName]      NVARCHAR (256) NOT NULL,
    [Role]          NVARCHAR (20)  NOT NULL,
    [CustomerId]    INT            NULL,
    [CreatedAt]     DATETIME2 (7)  NOT NULL,
    [LastLoginAt]   DATETIME2 (7)  NULL,
    [Phone]         NVARCHAR (20)  NULL,
    [PhoneVerified] BIT            DEFAULT (CONVERT([bit],(0))) NOT NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_Users_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[Customers] ([Id])
);


GO

CREATE UNIQUE NONCLUSTERED INDEX [IX_Users_TenantId_Email]
    ON [dbo].[Users]([TenantId] ASC, [Email] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_Users_CustomerId]
    ON [dbo].[Users]([CustomerId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_Users_TenantId]
    ON [dbo].[Users]([TenantId] ASC);


GO

