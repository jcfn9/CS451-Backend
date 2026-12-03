using Microsoft.EntityFrameworkCore;

namespace Backend.Data;

// The project has no EF migrations: tables are created by hand in SQLite.
// This adds the AI assistant's two tables if they are missing. It only ever
// runs CREATE ... IF NOT EXISTS, so it is safe on every startup and never
// touches existing tables or data. (The older AI_Chats table is left alone;
// it has no role or conversation column, so it can't store a chat thread.)
public static class AiSchemaInitializer
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS AI_Conversations (
            conversation_id INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            history_summary TEXT NULL,
            summarized_through_message_id INTEGER NULL,

            FOREIGN KEY (user_id)
                REFERENCES Users(user_id)
                ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS IX_AI_Conversations_user_updated
            ON AI_Conversations (user_id, updated_at);

        CREATE TABLE IF NOT EXISTS AI_Messages (
            message_id INTEGER PRIMARY KEY AUTOINCREMENT,
            conversation_id INTEGER NOT NULL,
            role TEXT NOT NULL CHECK (role IN ('user', 'assistant')),
            content TEXT NOT NULL,
            created_at TEXT NOT NULL,
            token_count INTEGER NULL,

            FOREIGN KEY (conversation_id)
                REFERENCES AI_Conversations(conversation_id)
                ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS IX_AI_Messages_conversation
            ON AI_Messages (conversation_id, message_id);
        """;

    public static async Task EnsureCreatedAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(Sql, cancellationToken);
    }
}
