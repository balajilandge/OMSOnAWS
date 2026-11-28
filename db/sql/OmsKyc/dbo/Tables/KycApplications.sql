CREATE TABLE [dbo].[KycApplications] (
    [Id]            INT             IDENTITY (1, 1) NOT NULL,
    [TenantId]      NVARCHAR (8)    NOT NULL,
    [CustomerId]    INT             NOT NULL,
    [NationalId]    NVARCHAR (30)   NOT NULL,
    [DateOfBirth]   DATE            NOT NULL,
    [Nationality]   NVARCHAR (256)  NOT NULL,
    [Address]       NVARCHAR (500)  NOT NULL,
    [Occupation]    NVARCHAR (256)  NOT NULL,
    [SourceOfFunds] NVARCHAR (256)  NOT NULL,
    [AnnualIncome]  DECIMAL (18, 2) NOT NULL,
    [Status]        NVARCHAR (20)   NOT NULL,
    [ReviewNotes]   NVARCHAR (1000) NULL,
    [ReviewedBy]    NVARCHAR (256)  NULL,
    [SubmittedAt]   DATETIME2 (7)   NOT NULL,
    [ReviewedAt]    DATETIME2 (7)   NULL,
    CONSTRAINT [PK_KycApplications] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_KycApplications_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[Customers] ([Id]) ON DELETE CASCADE
);


GO

CREATE NONCLUSTERED INDEX [IX_KycApplications_TenantId]
    ON [dbo].[KycApplications]([TenantId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_KycApplications_CustomerId]
    ON [dbo].[KycApplications]([CustomerId] ASC);


GO

CREATE NONCLUSTERED INDEX [IX_KycApplications_TenantId_Status]
    ON [dbo].[KycApplications]([TenantId] ASC, [Status] ASC);


GO

