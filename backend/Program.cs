using Backend.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);

// Register SQLite database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("DefaultConnection")
    )
);

// Allow React frontend to access the API
builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactPolicy", policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://localhost:3000"
            )
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

// Enable CORS
app.UseCors("ReactPolicy");

// Basic API test endpoint
app.MapGet("/api/health", () =>
{
    return Results.Ok(new
    {
        status = "success",
        message = "ASP.NET Core backend is running"
    });
});

app.MapGet("/api/database-status",
    async (AppDbContext db) =>
{
    var connection = db.Database.GetDbConnection();

    try
    {
        await connection.OpenAsync();

        return Results.Ok(new
        {
            status = "connected",
            database = connection.Database,
            message = "SQLite database connection successful"
        });
    }
    catch (Exception ex)
    {
        return Results.Problem(
            title: "Database connection failed",
            detail: ex.Message,
            statusCode: 500
        );
    }
    finally
    {
        await connection.CloseAsync();
    }
});

app.MapGet("/api/database-tables",
    async (AppDbContext db) =>
{
    var tables = new List<string>();

    var connection = db.Database.GetDbConnection();

    await connection.OpenAsync();

    try
    {
        using var command = connection.CreateCommand();

        command.CommandText = @"
            SELECT name
            FROM sqlite_master
            WHERE type = 'table'
              AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
        ";

        using var reader =
            await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }
    }
    finally
    {
        await connection.CloseAsync();
    }

    return Results.Ok(tables);
});

app.MapGet("/api/database-schema",
    async (AppDbContext db) =>
{
    var schema = new Dictionary<string, object>();

    var connection = db.Database.GetDbConnection();

    await connection.OpenAsync();

    try
    {
        var tableNames = new List<string>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = @"
                SELECT name
                FROM sqlite_master
                WHERE type = 'table'
                  AND name NOT LIKE 'sqlite_%'
                ORDER BY name;
            ";

            using var reader =
                await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                tableNames.Add(reader.GetString(0));
            }
        }

        foreach (var table in tableNames)
        {
            var columns = new List<object>();

            using var command = connection.CreateCommand();

            command.CommandText =
                "SELECT name, type, \"notnull\", pk " +
                "FROM pragma_table_info($tableName);";

            var parameter = command.CreateParameter();
            parameter.ParameterName = "$tableName";
            parameter.Value = table;
            command.Parameters.Add(parameter);

            using var reader =
                await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                columns.Add(new
                {
                    name = reader.GetString(0),
                    type = reader.GetString(1),
                    notNull = reader.GetInt64(2) == 1,
                    primaryKey = reader.GetInt64(3)
                });
            }

            schema[table] = columns;
        }
    }
    finally
    {
        await connection.CloseAsync();
    }

    return Results.Ok(schema);
});

app.MapGet("/api/users", async (AppDbContext db) =>
{
    var users = await db.Users
        .AsNoTracking()
        .Select(u => new
        {
            u.UserId,
            u.FirstName,
            u.LastName,
            u.Username
        })
        .ToListAsync();

    return Results.Ok(users);
});

app.Run();