-- Phase 4 schema upgrade (AI assistant tables) for a database created before phase 4.
-- Run once in SSMS against your database (after upgrade-phase2c.sql, if you have not run that yet), then:
--     dotnet run --project src/Ecom.Api -- setup
-- `setup` re-creates the Row-Level Security policy so the three new tables are tenant-isolated.
-- Safe to re-run. A fresh database does not need this script.

IF OBJECT_ID('dbo.ai_configs', 'U') IS NULL
CREATE TABLE dbo.ai_configs (
    id uniqueidentifier NOT NULL CONSTRAINT PK_ai_configs PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    is_enabled bit NOT NULL,
    assistant_name nvarchar(60) NOT NULL,
    instructions nvarchar(2000) NULL,
    allow_anonymous bit NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ai_configs_tenant_id')
    CREATE UNIQUE INDEX IX_ai_configs_tenant_id ON dbo.ai_configs (tenant_id);

IF OBJECT_ID('dbo.chat_conversations', 'U') IS NULL
CREATE TABLE dbo.chat_conversations (
    id uniqueidentifier NOT NULL CONSTRAINT PK_chat_conversations PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    customer_account_id uniqueidentifier NULL,
    secret_hash nvarchar(64) NOT NULL,
    status nvarchar(20) NOT NULL,
    handoff_reason nvarchar(300) NULL,
    created_at datetime2 NOT NULL,
    last_message_at datetime2 NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_chat_conversations_tenant_id_status_last_message_at')
    CREATE INDEX IX_chat_conversations_tenant_id_status_last_message_at ON dbo.chat_conversations (tenant_id, status, last_message_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_chat_conversations_customer_account_id')
    CREATE INDEX IX_chat_conversations_customer_account_id ON dbo.chat_conversations (customer_account_id);

IF OBJECT_ID('dbo.chat_messages', 'U') IS NULL
CREATE TABLE dbo.chat_messages (
    id uniqueidentifier NOT NULL CONSTRAINT PK_chat_messages PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    conversation_id uniqueidentifier NOT NULL,
    role nvarchar(12) NOT NULL,
    text nvarchar(4000) NOT NULL,
    staff_user_id uniqueidentifier NULL,
    input_tokens int NULL,
    output_tokens int NULL,
    created_at datetime2 NOT NULL,
    CONSTRAINT FK_chat_messages_chat_conversations FOREIGN KEY (conversation_id) REFERENCES dbo.chat_conversations (id)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_chat_messages_conversation_id_created_at')
    CREATE INDEX IX_chat_messages_conversation_id_created_at ON dbo.chat_messages (conversation_id, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_chat_messages_tenant_id_role_created_at')
    CREATE INDEX IX_chat_messages_tenant_id_role_created_at ON dbo.chat_messages (tenant_id, role, created_at);
GO
