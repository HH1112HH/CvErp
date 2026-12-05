using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace CvErp.Infrastructure.Chat;

public sealed record SqlValidationResult(bool IsValid, string? Error, IReadOnlyList<string> Views)
{
    public static SqlValidationResult Fail(string error) => new(false, error, Array.Empty<string>());
}

/// <summary>
/// Cổng an toàn cho mọi câu SQL do trợ lý sinh ra (kể cả SQL mẫu): phân tích bằng parser T-SQL chính thức
/// (ScriptDom) thay vì regex. Chỉ chấp nhận đúng MỘT câu SELECT (cho phép CTE, JOIN, subquery, GROUP BY),
/// chỉ đọc view trong danh sách trắng mà vai trò người hỏi được xem; chặn SELECT INTO, FOR XML/JSON, hint
/// OPTION, OPENROWSET/OPENQUERY/OPENDATASOURCE, hàm bảng, UDF có schema, biến @@ và tên 3–4 phần.
/// </summary>
public static class SqlSafetyValidator
{
    public const int MaxSqlLength = 4000;

    public static SqlValidationResult Validate(string? sql, IReadOnlySet<string> allowedViews)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return SqlValidationResult.Fail("Câu truy vấn rỗng.");
        }

        if (sql.Length > MaxSqlLength)
        {
            return SqlValidationResult.Fail($"Câu truy vấn dài quá {MaxSqlLength} ký tự.");
        }

        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        TSqlFragment fragment;
        IList<ParseError> errors;
        using (var reader = new StringReader(sql))
        {
            fragment = parser.Parse(reader, out errors);
        }

        if (errors.Count > 0)
        {
            return SqlValidationResult.Fail($"SQL không hợp lệ: {errors[0].Message}");
        }

        if (fragment is not TSqlScript script || script.Batches.Count != 1 || script.Batches[0].Statements.Count != 1)
        {
            return SqlValidationResult.Fail("Chỉ cho phép đúng một câu lệnh SELECT.");
        }

        if (script.Batches[0].Statements[0] is not SelectStatement select || select is SelectStatementSnippet)
        {
            return SqlValidationResult.Fail("Chỉ cho phép câu lệnh SELECT (không INSERT/UPDATE/DELETE/EXEC/DDL).");
        }

        if (select.Into is not null || select.On is not null)
        {
            return SqlValidationResult.Fail("Không cho phép SELECT INTO.");
        }

        if (select.OptimizerHints.Count > 0 || select.ComputeClauses.Count > 0)
        {
            return SqlValidationResult.Fail("Không cho phép OPTION/COMPUTE trong truy vấn.");
        }

        // Phạm vi CTE theo đúng T-SQL: thân CTE thứ i chỉ thấy các CTE khai báo trước nó (và chính nó nếu
        // đệ quy); câu chính thấy tất cả. Nếu gộp chung, "WITH a AS (SELECT * FROM Items), Items AS (...)"
        // sẽ cho tham chiếu tới bảng thật dbo.Items lọt qua như một CTE.
        var ctes = select.WithCtesAndXmlNamespaces;
        if (ctes?.XmlNamespaces is not null)
        {
            return SqlValidationResult.Fail("Không cho phép WITH XMLNAMESPACES.");
        }

        // So khớp tên CTE phân biệt hoa thường: trên DB collation phân biệt hoa thường, "items" (CTE) khác
        // "Items" (bảng thật); với collation không phân biệt, cách này chỉ chặt hơn (fail closed).
        var scope = new HashSet<string>(StringComparer.Ordinal);
        var views = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cte in ctes?.CommonTableExpressions ?? Enumerable.Empty<CommonTableExpression>())
        {
            var name = cte.ExpressionName.Value;
            if (ChatCatalog.IsKnownView(name) || !scope.Add(name))
            {
                return SqlValidationResult.Fail($"Tên CTE {name} trùng tên view hoặc CTE khác.");
            }

            var error = Visit(cte.QueryExpression, allowedViews, scope, views);
            if (error is not null)
            {
                return SqlValidationResult.Fail(error);
            }
        }

        var mainError = Visit(select.QueryExpression, allowedViews, scope, views);
        if (mainError is not null)
        {
            return SqlValidationResult.Fail(mainError);
        }

        if (views.Count == 0)
        {
            return SqlValidationResult.Fail("Truy vấn phải đọc ít nhất một view báo cáo.");
        }

        return new SqlValidationResult(true, null, views.OrderBy(x => x, StringComparer.Ordinal).ToList());
    }

    private static string? Visit(TSqlFragment fragment, IReadOnlySet<string> allowedViews,
        IReadOnlySet<string> cteScope, HashSet<string> views)
    {
        var visitor = new SafetyVisitor(allowedViews, new HashSet<string>(cteScope, StringComparer.Ordinal));
        fragment.Accept(visitor);
        views.UnionWith(visitor.Views);
        return visitor.Error;
    }

    /// <summary>
    /// Danh sách trắng hàm dựng sẵn (tổng hợp, cửa sổ, số, chuỗi, ngày). Hàm metadata/bảo mật
    /// (OBJECT_DEFINITION, SUSER_SNAME, DB_NAME, HAS_PERMS_BY_NAME...) và hàm sinh chuỗi lớn (REPLICATE, SPACE)
    /// không nằm trong danh sách. CAST/CONVERT/COALESCE/NULLIF/IIF/LEFT/RIGHT là nút cú pháp riêng, không qua đây.
    /// </summary>
    private static readonly HashSet<string> AllowedFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "COUNT", "COUNT_BIG", "SUM", "AVG", "MIN", "MAX", "STDEV", "STDEVP", "VAR", "VARP", "STRING_AGG",
        "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE", "LAG", "LEAD", "FIRST_VALUE", "LAST_VALUE", "PERCENT_RANK",
        "CUME_DIST",
        "ABS", "ROUND", "CEILING", "FLOOR", "POWER", "SQRT", "SQUARE", "SIGN", "LOG", "LOG10", "EXP",
        "LEN", "SUBSTRING", "UPPER", "LOWER", "LTRIM", "RTRIM", "TRIM", "CONCAT", "CONCAT_WS", "REPLACE",
        "CHARINDEX", "PATINDEX",
        "GETDATE", "SYSDATETIME", "DATEADD", "DATEDIFF", "DATEFROMPARTS", "EOMONTH", "YEAR", "MONTH", "DAY",
        "DATEPART", "DATENAME", "ISNULL", "CHOOSE"
    };

    private sealed class SafetyVisitor : TSqlFragmentVisitor
    {
        private readonly IReadOnlySet<string> _allowed;
        private readonly HashSet<string> _ctes;

        public SafetyVisitor(IReadOnlySet<string> allowed, HashSet<string> ctes)
        {
            _allowed = allowed;
            _ctes = ctes;
        }

        public string? Error { get; private set; }
        public HashSet<string> Views { get; } = new(StringComparer.OrdinalIgnoreCase);

        private void Reject(string message) => Error ??= message;

        public override void Visit(TableReference node)
        {
            var allowedShape = node is NamedTableReference or QueryDerivedTable or JoinTableReference
                or JoinParenthesisTableReference or InlineDerivedTable or PivotedTableReference
                or UnpivotedTableReference;
            if (!allowedShape)
            {
                Reject($"Không cho phép nguồn dữ liệu kiểu {node.GetType().Name} (OPENROWSET, hàm bảng, biến bảng...).");
            }
        }

        public override void Visit(NamedTableReference node)
        {
            var name = node.SchemaObject;
            if (name.ServerIdentifier is not null || name.DatabaseIdentifier is not null)
            {
                Reject("Không cho phép truy vấn sang database/server khác.");
                return;
            }

            var baseName = name.BaseIdentifier.Value;
            var schema = name.SchemaIdentifier?.Value;
            if (schema is null && _ctes.Contains(baseName))
            {
                return;
            }

            if (schema is not null && !string.Equals(schema, "dbo", StringComparison.OrdinalIgnoreCase))
            {
                Reject($"Không cho phép đọc đối tượng thuộc schema {schema}.");
                return;
            }

            if (_allowed.Contains(baseName))
            {
                Views.Add(baseName);
                return;
            }

            Reject(ChatCatalog.IsKnownView(baseName)
                ? $"Vai trò của bạn không được xem dữ liệu {baseName}."
                : $"Không cho phép đọc {baseName}: trợ lý chỉ truy vấn các view báo cáo được cấp quyền.");
        }

        public override void Visit(FunctionCall node)
        {
            if (node.CallTarget is not null)
            {
                Reject("Không cho phép gọi hàm do người dùng định nghĩa hoặc phương thức đối tượng.");
                return;
            }

            if (!AllowedFunctions.Contains(node.FunctionName.Value))
            {
                Reject($"Không cho phép hàm {node.FunctionName.Value.ToUpperInvariant()} trong truy vấn hỏi dữ liệu.");
            }
        }

        public override void Visit(ParameterlessCall node)
        {
            if (node.ParameterlessCallType != ParameterlessCallType.CurrentTimestamp)
            {
                Reject("Không cho phép đọc thông tin phiên/người dùng SQL.");
            }
        }

        public override void Visit(NextValueForExpression node) =>
            Reject("Không cho phép NEXT VALUE FOR (có tác dụng phụ).");

        public override void Visit(OdbcFunctionCall node) =>
            Reject("Không cho phép hàm ODBC {fn ...}.");

        public override void Visit(PartitionFunctionCall node) =>
            Reject("Không cho phép $PARTITION.");

        public override void Visit(GlobalVariableExpression node) =>
            Reject("Không cho phép đọc biến hệ thống @@.");

        public override void Visit(VariableReference node) =>
            Reject("Không cho phép dùng biến trong truy vấn.");

        public override void Visit(ForClause node) =>
            Reject("Không cho phép FOR XML/JSON/BROWSE/UPDATE.");

        public override void Visit(TableHint node) =>
            Reject("Không cho phép table hint.");
    }
}
