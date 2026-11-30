using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace SimpleChatServer;

public sealed record UserInfo(int Id, string Username, string Email);
public sealed record ConvInfo(int Id, string OtherUsername, int OtherUserId, int Unread, string LastTime, string LastMessage);
public sealed record MessageInfo(int Id, string Sender, string SentAt, string Content);

/// <summary>
/// SQLite database: Users, Conversations, Conversation_Members, Messages.
/// Every public method takes a lock, so many client Tasks can call it safely.
/// </summary>
public sealed class Database
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS Users(
            user_id       INTEGER PRIMARY KEY AUTOINCREMENT,
            username      TEXT NOT NULL UNIQUE COLLATE NOCASE,
            email         TEXT NOT NULL UNIQUE COLLATE NOCASE,
            password_hash TEXT NOT NULL,
            password_salt TEXT NOT NULL,
            avatar        TEXT,
            status        INTEGER NOT NULL DEFAULT 0,
            created_at    TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS Conversations(
            conversation_id INTEGER PRIMARY KEY AUTOINCREMENT,
            created_at      TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS Conversation_Members(
            conversation_id INTEGER NOT NULL REFERENCES Conversations(conversation_id) ON DELETE CASCADE,
            user_id         INTEGER NOT NULL REFERENCES Users(user_id),
            PRIMARY KEY (conversation_id, user_id)
        );
        CREATE TABLE IF NOT EXISTS Messages(
            message_id      INTEGER PRIMARY KEY AUTOINCREMENT,
            conversation_id INTEGER NOT NULL REFERENCES Conversations(conversation_id) ON DELETE CASCADE,
            sender_id       INTEGER NOT NULL REFERENCES Users(user_id),
            content         TEXT NOT NULL,
            sent_at         TEXT NOT NULL,
            is_read         INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS idx_messages_conv ON Messages(conversation_id, message_id);
        UPDATE Users SET status = 0;
        """;

    private readonly string _connectionString;
    private readonly object _gate = new();

    public Database(string path)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        lock (_gate)
        {
            using SqliteConnection c = Open();
            Exec(c, Schema);
        }
    }

    // ---------------- helpers ----------------

    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Exec(c, "PRAGMA foreign_keys = ON;");
        return c;
    }

    private static SqliteCommand Cmd(SqliteConnection c, string sql, params (string Name, object? Value)[] ps)
    {
        SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in ps)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static void Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] ps)
    {
        using SqliteCommand cmd = Cmd(c, sql, ps);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql, params (string Name, object? Value)[] ps)
    {
        using SqliteCommand cmd = Cmd(c, sql, ps);
        return cmd.ExecuteScalar();
    }

    private static string Hash(string password, byte[] salt) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32));

    // ---------------- users ----------------

    /// <summary>Returns an error message, or null when the account was created.</summary>
    public string? Register(string username, string email, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        string hash = Hash(password, salt);
        lock (_gate)
        {
            using SqliteConnection c = Open();
            if (Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM Users WHERE username = @u", ("@u", username))) > 0)
                return "Username already exists.";
            if (Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM Users WHERE email = @e", ("@e", email))) > 0)
                return "Email is already registered.";

            Exec(c,
                "INSERT INTO Users(username, email, password_hash, password_salt, created_at) VALUES(@u, @e, @h, @s, @t)",
                ("@u", username), ("@e", email), ("@h", hash), ("@s", Convert.ToBase64String(salt)), ("@t", Now()));
            return null;
        }
    }

    public UserInfo? Login(string username, string password)
    {
        int id = 0;
        string name = "", email = "", hash = "", salt = "";
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c,
                "SELECT user_id, username, email, password_hash, password_salt FROM Users WHERE username = @u",
                ("@u", username));
            using SqliteDataReader r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            id = r.GetInt32(0);
            name = r.GetString(1);
            email = r.GetString(2);
            hash = r.GetString(3);
            salt = r.GetString(4);
        }

        string attempt = Hash(password, Convert.FromBase64String(salt));
        bool ok = CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(hash), Convert.FromBase64String(attempt));
        return ok ? new UserInfo(id, name, email) : null;
    }

    public void SetStatus(int userId, bool online)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            Exec(c, "UPDATE Users SET status = @s WHERE user_id = @id", ("@s", online ? 1 : 0), ("@id", userId));
        }
    }

    public UserInfo? FindUser(string username)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c, "SELECT user_id, username, email FROM Users WHERE username = @u", ("@u", username));
            using SqliteDataReader r = cmd.ExecuteReader();
            return r.Read() ? new UserInfo(r.GetInt32(0), r.GetString(1), r.GetString(2)) : null;
        }
    }

    public List<UserInfo> SearchUsers(string query, int exceptUserId)
    {
        var list = new List<UserInfo>();
        string pattern = "%" + query.Replace("_", "\\_") + "%";
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c,
                "SELECT user_id, username, email FROM Users WHERE user_id <> @me AND username LIKE @q ESCAPE '\\' ORDER BY username LIMIT 20",
                ("@me", exceptUserId), ("@q", pattern));
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new UserInfo(r.GetInt32(0), r.GetString(1), r.GetString(2)));
        }
        return list;
    }

    // ---------------- conversations ----------------

    public int GetOrCreateConversation(int userA, int userB)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            object? existing = Scalar(c, """
                SELECT m1.conversation_id
                FROM Conversation_Members m1
                JOIN Conversation_Members m2 ON m1.conversation_id = m2.conversation_id
                WHERE m1.user_id = @a AND m2.user_id = @b
                LIMIT 1
                """, ("@a", userA), ("@b", userB));
            if (existing != null && existing != DBNull.Value) return Convert.ToInt32(existing);

            Exec(c, "INSERT INTO Conversations(created_at) VALUES(@t)", ("@t", Now()));
            int id = Convert.ToInt32(Scalar(c, "SELECT MAX(conversation_id) FROM Conversations"));
            Exec(c, "INSERT INTO Conversation_Members(conversation_id, user_id) VALUES(@c, @u)", ("@c", id), ("@u", userA));
            Exec(c, "INSERT INTO Conversation_Members(conversation_id, user_id) VALUES(@c, @u)", ("@c", id), ("@u", userB));
            return id;
        }
    }

    /// <summary>All conversations of a user (or only one), with unread count and last message.</summary>
    public List<ConvInfo> GetConversations(int me, int? convId = null)
    {
        string sql = """
            SELECT c.conversation_id, u.user_id, u.username,
                   (SELECT COUNT(*) FROM Messages m
                     WHERE m.conversation_id = c.conversation_id AND m.sender_id <> @me AND m.is_read = 0),
                   COALESCE((SELECT m.sent_at FROM Messages m
                     WHERE m.conversation_id = c.conversation_id ORDER BY m.message_id DESC LIMIT 1), c.created_at),
                   COALESCE((SELECT m.content FROM Messages m
                     WHERE m.conversation_id = c.conversation_id ORDER BY m.message_id DESC LIMIT 1), '')
            FROM Conversations c
            JOIN Conversation_Members me_m ON me_m.conversation_id = c.conversation_id AND me_m.user_id = @me
            JOIN Conversation_Members ot_m ON ot_m.conversation_id = c.conversation_id AND ot_m.user_id <> @me
            JOIN Users u ON u.user_id = ot_m.user_id
            """;
        var ps = new List<(string Name, object? Value)> { ("@me", me) };
        if (convId != null)
        {
            sql += " WHERE c.conversation_id = @cid";
            ps.Add(("@cid", convId.Value));
        }

        var list = new List<ConvInfo>();
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c, sql, ps.ToArray());
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ConvInfo(r.GetInt32(0), r.GetString(2), r.GetInt32(1), r.GetInt32(3), r.GetString(4), r.GetString(5)));
        }
        return list;
    }

    public bool IsMember(int convId, int userId)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            return Convert.ToInt32(Scalar(c,
                "SELECT COUNT(*) FROM Conversation_Members WHERE conversation_id = @c AND user_id = @u",
                ("@c", convId), ("@u", userId))) > 0;
        }
    }

    public List<int> GetMemberIds(int convId)
    {
        var ids = new List<int>();
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c, "SELECT user_id FROM Conversation_Members WHERE conversation_id = @c", ("@c", convId));
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetInt32(0));
        }
        return ids;
    }

    // ---------------- messages ----------------

    public MessageInfo AddMessage(int convId, int senderId, string senderName, string content)
    {
        string now = Now();
        lock (_gate)
        {
            using SqliteConnection c = Open();
            Exec(c,
                "INSERT INTO Messages(conversation_id, sender_id, content, sent_at) VALUES(@c, @s, @t, @d)",
                ("@c", convId), ("@s", senderId), ("@t", content), ("@d", now));
            int id = Convert.ToInt32(Scalar(c, "SELECT last_insert_rowid()"));
            return new MessageInfo(id, senderName, now, content);
        }
    }

    public List<MessageInfo> GetMessages(int convId, int limit = 200)
    {
        var list = new List<MessageInfo>();
        lock (_gate)
        {
            using SqliteConnection c = Open();
            using SqliteCommand cmd = Cmd(c, """
                SELECT * FROM (
                    SELECT m.message_id AS id, u.username AS sender, m.sent_at AS sent_at, m.content AS content
                    FROM Messages m JOIN Users u ON u.user_id = m.sender_id
                    WHERE m.conversation_id = @c
                    ORDER BY m.message_id DESC LIMIT @n
                ) AS t ORDER BY id ASC
                """, ("@c", convId), ("@n", limit));
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new MessageInfo(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        }
        return list;
    }

    /// <summary>Marks the other person's messages as read.</summary>
    public void MarkRead(int convId, int readerId)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            Exec(c, "UPDATE Messages SET is_read = 1 WHERE conversation_id = @c AND sender_id <> @u AND is_read = 0",
                ("@c", convId), ("@u", readerId));
        }
    }

    /// <summary>Deletes a message only if it belongs to userId. Returns its conversation id, or null.</summary>
    public int? DeleteMessage(int messageId, int userId)
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            object? conv = Scalar(c, "SELECT conversation_id FROM Messages WHERE message_id = @m AND sender_id = @u",
                ("@m", messageId), ("@u", userId));
            if (conv == null || conv == DBNull.Value) return null;
            Exec(c, "DELETE FROM Messages WHERE message_id = @m", ("@m", messageId));
            return Convert.ToInt32(conv);
        }
    }

    // ---------------- statistics (used by the HTTP API) ----------------

    public int CountUsers()
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            return Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM Users"));
        }
    }

    public int CountMessages()
    {
        lock (_gate)
        {
            using SqliteConnection c = Open();
            return Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM Messages"));
        }
    }
}
