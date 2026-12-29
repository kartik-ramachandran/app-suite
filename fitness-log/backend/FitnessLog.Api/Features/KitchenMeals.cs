using System.Globalization;
using Microsoft.Data.Sqlite;

namespace FitnessLog.Api.Features;

/// <summary>
/// Meals from Kitchen Manager's meal log (its table "MealLog": UserId, LoggedDate
/// yyyy-MM-dd, Calories, Protein, Carbs, Fat), beside each day's training.
///
/// Kitchen Manager is a separate Atrium app with its own database in the sibling
/// data folder. It is opened READ-ONLY and never written; meals are logged in
/// Kitchen Manager. A missing database, table or column means "Kitchen Manager
/// isn't set up", which the page shows as a short note.
///
/// Rows are matched by account: the Kitchen Manager user with the same email as
/// the signed-in user here (in Atrium's local mode both are the owner account).
/// </summary>
public sealed class KitchenMeals
{
    public const string Slug = "kitchen-manager";
    private static readonly string[] MealColumns = ["UserId", "LoggedDate", "Calories", "Protein", "Carbs", "Fat"];

    public sealed record Result(bool Connected, string? Note, List<MealDayRow> Meals);

    private readonly ILogger<KitchenMeals> _logger;
    private readonly string? _overridePath;

    public KitchenMeals(ILogger<KitchenMeals> logger, IConfiguration config)
    {
        _logger = logger;
        _overridePath = config["Siblings:KitchenManagerDb"];
    }

    public const string NotInAtrium = "Meals come from Kitchen Manager when both apps run in Atrium.";
    public const string NotSetUp = "Kitchen Manager isn't set up yet. Log meals there and they show up here.";

    /// <summary>Meals logged on [from, to] (yyyy-MM-dd, inclusive) by the user with <paramref name="email"/>.</summary>
    public Result Read(string email, DateTime from, DateTime to)
    {
        var path = string.IsNullOrWhiteSpace(_overridePath) ? AppData.SiblingDatabase(Slug) : _overridePath;
        if (path is null) return new(false, NotInAtrium, []);
        if (!File.Exists(path) || new FileInfo(path).Length == 0) return new(false, NotSetUp, []);
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            if (!HasColumns(conn, "MealLog", MealColumns) || !HasColumns(conn, "Users", ["Id", "Email"]))
                return new(false, NotSetUp, []);

            string? kitchenUser;
            using (var c = conn.CreateCommand())
            {
                c.CommandText = "SELECT CAST(\"Id\" AS TEXT) FROM \"Users\" WHERE lower(\"Email\") = lower($email) LIMIT 1";
                c.Parameters.AddWithValue("$email", email);
                kitchenUser = c.ExecuteScalar() as string;
            }
            if (kitchenUser is null) return new(true, "No meals logged in Kitchen Manager yet.", []);

            var meals = new List<MealDayRow>();
            using (var c = conn.CreateCommand())
            {
                c.CommandText = """
                    SELECT "LoggedDate", "Calories", "Protein", "Carbs", "Fat" FROM "MealLog"
                    WHERE CAST("UserId" AS TEXT) = $user AND "LoggedDate" >= $from AND "LoggedDate" < $until
                    LIMIT 5000
                    """;
                c.Parameters.AddWithValue("$user", kitchenUser);
                c.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                c.Parameters.AddWithValue("$until", to.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                using var r = c.ExecuteReader();
                while (r.Read())
                    meals.Add(new MealDayRow
                    {
                        LoggedDate = r.IsDBNull(0) ? null : r.GetValue(0)?.ToString(),
                        Calories = Num(r, 1), Protein = Num(r, 2), Carbs = Num(r, 3), Fat = Num(r, 4),
                    });
            }
            return new(true, null, meals);
        }
        catch (SqliteException ex)
        {
            _logger.LogInformation(ex, "Kitchen Manager's database couldn't be read");
            return new(false, NotSetUp, []);
        }
    }

    private static double? Num(SqliteDataReader r, int i)
    {
        if (r.IsDBNull(i)) return null;
        return double.TryParse(Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static bool HasColumns(SqliteConnection conn, string table, string[] columns)
    {
        using var c = conn.CreateCommand();
        c.CommandText = "SELECT name FROM pragma_table_info($t)";
        c.Parameters.AddWithValue("$t", table);
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var r = c.ExecuteReader();
        while (r.Read()) have.Add(r.GetString(0));
        return columns.All(have.Contains);
    }
}
