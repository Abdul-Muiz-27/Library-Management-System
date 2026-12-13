namespace Library_Management_System.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                SqlServerTestScope.ConnectionEnvironmentVariable)))
        {
            Skip = $"Set {SqlServerTestScope.ConnectionEnvironmentVariable} to the verified disposable SQL Server test database.";
        }
    }
}
