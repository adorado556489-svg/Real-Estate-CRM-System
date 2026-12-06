BEGIN TRANSACTION;
CREATE TABLE [CommissionRules] (
    [CommissionRuleId] int NOT NULL IDENTITY,
    [RuleCode] nvarchar(50) NOT NULL,
    [Name] nvarchar(150) NOT NULL,
    [Description] nvarchar(500) NULL,
    [CalculationType] nvarchar(20) NOT NULL DEFAULT N'Percentage',
    [RatePercent] decimal(7,4) NOT NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedByUserId] nvarchar(450) NOT NULL,
    [UpdatedByUserId] nvarchar(450) NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_CommissionRules] PRIMARY KEY ([CommissionRuleId]),
    CONSTRAINT [CK_CommissionRules_CalculationType] CHECK ([CalculationType] IN (N'Percentage')),
    CONSTRAINT [CK_CommissionRules_CreatedByUserId_NotBlank] CHECK (LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0),
    CONSTRAINT [CK_CommissionRules_Name_NotBlank] CHECK (LEN(LTRIM(RTRIM([Name]))) > 0),
    CONSTRAINT [CK_CommissionRules_RatePercent] CHECK ([RatePercent] > 0 AND [RatePercent] <= 100),
    CONSTRAINT [CK_CommissionRules_RuleCode_NotBlank] CHECK (LEN(LTRIM(RTRIM([RuleCode]))) > 0)
);

CREATE TABLE [AgentCommissions] (
    [AgentCommissionId] int NOT NULL IDENTITY,
    [CommissionCode] nvarchar(50) NOT NULL,
    [SalesOpportunityId] int NOT NULL,
    [OfferId] int NOT NULL,
    [CommissionRuleId] int NOT NULL,
    [CreditedAgentUserId] nvarchar(450) NOT NULL,
    [AppliedRuleCode] nvarchar(50) NOT NULL,
    [AppliedRuleName] nvarchar(150) NOT NULL,
    [AppliedCalculationType] nvarchar(20) NOT NULL DEFAULT N'Percentage',
    [AppliedRatePercent] decimal(7,4) NOT NULL,
    [BasisAmount] decimal(18,2) NOT NULL,
    [CommissionAmount] decimal(18,2) NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Pending',
    [EarnedDate] date NOT NULL,
    [IdempotencyKey] nvarchar(64) NULL,
    [Notes] nvarchar(1000) NULL,
    [CreatedByUserId] nvarchar(450) NOT NULL,
    [ApprovedByUserId] nvarchar(450) NULL,
    [ApprovedAt] datetime2 NULL,
    [PaidByUserId] nvarchar(450) NULL,
    [PaidAt] datetime2 NULL,
    [PayoutDate] date NULL,
    [PayoutMethod] nvarchar(30) NULL,
    [PayoutReference] nvarchar(100) NULL,
    [CancelledByUserId] nvarchar(450) NULL,
    [CancelledAt] datetime2 NULL,
    [CancellationReason] nvarchar(500) NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_AgentCommissions] PRIMARY KEY ([AgentCommissionId]),
    CONSTRAINT [CK_AgentCommissions_AppliedCalculationType] CHECK ([AppliedCalculationType] IN (N'Percentage')),
    CONSTRAINT [CK_AgentCommissions_AppliedRatePercent] CHECK ([AppliedRatePercent] > 0 AND [AppliedRatePercent] <= 100),
    CONSTRAINT [CK_AgentCommissions_BasisAmount] CHECK ([BasisAmount] > 0),
    CONSTRAINT [CK_AgentCommissions_CommissionAmount] CHECK ([CommissionAmount] >= 0),
    CONSTRAINT [CK_AgentCommissions_PayoutMethod] CHECK ([PayoutMethod] IS NULL OR [PayoutMethod] IN (N'BankTransfer', N'Check', N'Cash', N'OnlinePayment', N'Other')),
    CONSTRAINT [CK_AgentCommissions_RequiredStrings_NotBlank] CHECK (LEN(LTRIM(RTRIM([CommissionCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleName]))) > 0 AND LEN(LTRIM(RTRIM([CreditedAgentUserId]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0),
    CONSTRAINT [CK_AgentCommissions_Status] CHECK ([Status] IN (N'Pending', N'Approved', N'Paid', N'Cancelled')),
    CONSTRAINT [CK_AgentCommissions_StatusAudit] CHECK (([Status] = N'Pending' AND [ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Approved' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Paid' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NOT NULL AND [PaidByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([PaidByUserId]))) > 0 AND [PayoutDate] IS NOT NULL AND [PayoutDate] >= [EarnedDate] AND [PayoutMethod] IS NOT NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = N'Cancelled' AND [CancelledAt] IS NOT NULL AND [CancelledByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([CancelledByUserId]))) > 0 AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND (([ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL) OR ([ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0)))),
    CONSTRAINT [FK_AgentCommissions_CommissionRules_CommissionRuleId] FOREIGN KEY ([CommissionRuleId]) REFERENCES [CommissionRules] ([CommissionRuleId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_AgentCommissions_Offers_OfferId] FOREIGN KEY ([OfferId]) REFERENCES [Offers] ([OfferId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_AgentCommissions_SalesOpportunities_SalesOpportunityId] FOREIGN KEY ([SalesOpportunityId]) REFERENCES [SalesOpportunities] ([SalesOpportunityId]) ON DELETE NO ACTION
);

CREATE INDEX [IX_AgentCommissions_CommissionRuleId] ON [AgentCommissions] ([CommissionRuleId]);

CREATE INDEX [IX_AgentCommissions_CreditedAgentUserId_Status_EarnedDate] ON [AgentCommissions] ([CreditedAgentUserId], [Status], [EarnedDate]);

CREATE INDEX [IX_AgentCommissions_OfferId] ON [AgentCommissions] ([OfferId]);

CREATE INDEX [IX_AgentCommissions_Status_EarnedDate] ON [AgentCommissions] ([Status], [EarnedDate]);

CREATE UNIQUE INDEX [UX_AgentCommissions_CommissionCode] ON [AgentCommissions] ([CommissionCode]);

CREATE UNIQUE INDEX [UX_AgentCommissions_IdempotencyKey] ON [AgentCommissions] ([IdempotencyKey]) WHERE [IdempotencyKey] IS NOT NULL;

CREATE UNIQUE INDEX [UX_AgentCommissions_SalesOpportunity_Active] ON [AgentCommissions] ([SalesOpportunityId]) WHERE [Status] IN (N'Pending', N'Approved', N'Paid');

CREATE UNIQUE INDEX [UX_CommissionRules_RuleCode] ON [CommissionRules] ([RuleCode]);

CREATE UNIQUE INDEX [UX_CommissionRules_SingleActive] ON [CommissionRules] ([IsActive]) WHERE [IsActive] = 1;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261128002943_AddCommissionManagement', N'10.0.14');

COMMIT;
GO
