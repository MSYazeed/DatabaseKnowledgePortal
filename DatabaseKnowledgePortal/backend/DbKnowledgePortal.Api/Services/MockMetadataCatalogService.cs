using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public sealed class MockMetadataCatalogService : IMetadataCatalogService
{
    private readonly Dictionary<string, TableInfo> _tables;
    private readonly List<DatabaseObjectSummary> _views;
    private readonly List<DatabaseObjectSummary> _procedures;
    private readonly List<DatabaseObjectSummary> _catalog;
    private readonly IReadOnlyList<DomainGroup> _domains;
    private readonly List<DatabaseObjectSummary> _recentlyViewed;
    private readonly List<DatabaseObjectSummary> _topConnectedTables;

    public MockMetadataCatalogService()
    {
        _tables = CreateTables().ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

        _views =
        [
            new DatabaseObjectSummary(
                "reporting.vwCustomerOrderSummary",
                "reporting",
                "vwCustomerOrderSummary",
                DatabaseObjectType.View,
                "Flattens customers with latest order metrics for account dashboards.",
                "customers",
                7
            ),
            new DatabaseObjectSummary(
                "billing.vwOutstandingInvoices",
                "billing",
                "vwOutstandingInvoices",
                DatabaseObjectType.View,
                "Provides overdue invoice balances grouped by customer and billing cycle.",
                "billing",
                5
            ),
            new DatabaseObjectSummary(
                "inventory.vwProductDemandTrends",
                "inventory",
                "vwProductDemandTrends",
                DatabaseObjectType.View,
                "Aggregates historical order lines into monthly demand trends per product.",
                "inventory",
                4
            )
        ];

        _procedures =
        [
            new DatabaseObjectSummary(
                "dbo.uspGenerateInvoice",
                "dbo",
                "uspGenerateInvoice",
                DatabaseObjectType.StoredProcedure,
                "Creates invoice records from released orders and writes audit events.",
                "billing",
                8
            ),
            new DatabaseObjectSummary(
                "audit.uspArchiveChangeLog",
                "audit",
                "uspArchiveChangeLog",
                DatabaseObjectType.StoredProcedure,
                "Moves old change-log rows into archive storage for retention management.",
                "audit",
                3
            ),
            new DatabaseObjectSummary(
                "security.uspSyncUsersFromHr",
                "security",
                "uspSyncUsersFromHr",
                DatabaseObjectType.StoredProcedure,
                "Synchronizes user identities and role attributes from HR exports.",
                "users",
                2
            )
        ];

        var tableSummaries = _tables.Values
            .Select(table => new DatabaseObjectSummary(
                table.Id,
                table.Schema,
                table.Name,
                DatabaseObjectType.Table,
                table.Summary,
                table.Domain,
                table.RelatedTables.Count + table.Dependencies.Count
            ));

        var columnSummaries = _tables.Values
            .SelectMany(table => table.Columns.Select(column => new DatabaseObjectSummary(
                $"{table.Id}.{column.Name}",
                table.Schema,
                $"{table.Name}.{column.Name}",
                DatabaseObjectType.Column,
                column.Description,
                table.Domain,
                table.RelatedTables.Count
            )));

        _catalog = tableSummaries
            .Concat(_views)
            .Concat(_procedures)
            .Concat(columnSummaries)
            .OrderBy(item => item.ObjectType)
            .ThenBy(item => item.Schema)
            .ThenBy(item => item.Name)
            .ToList();

        _topConnectedTables = _catalog
            .Where(item => item.ObjectType == DatabaseObjectType.Table)
            .OrderByDescending(item => item.ConnectionScore)
            .Take(5)
            .ToList();

        _recentlyViewed =
        [
            FindCatalogById("dbo.Orders"),
            FindCatalogById("billing.Invoices"),
            FindCatalogById("dbo.Customers"),
            FindCatalogById("audit.ChangeLog"),
            FindCatalogById("inventory.Products")
        ];

        _domains = BuildDomains();
    }

    public IReadOnlyList<DatabaseObjectSummary> GetCatalog(string? search, IReadOnlyCollection<DatabaseObjectType>? types)
    {
        var query = _catalog.AsEnumerable();

        if (types is { Count: > 0 })
        {
            var typeSet = types.ToHashSet();
            query = query.Where(item => typeSet.Contains(item.ObjectType));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchValue = search.Trim();

            query = query.Where(item =>
                item.Name.Contains(searchValue, StringComparison.OrdinalIgnoreCase) ||
                item.Schema.Contains(searchValue, StringComparison.OrdinalIgnoreCase) ||
                item.Id.Contains(searchValue, StringComparison.OrdinalIgnoreCase) ||
                item.Summary.Contains(searchValue, StringComparison.OrdinalIgnoreCase) ||
                item.Domain.Contains(searchValue, StringComparison.OrdinalIgnoreCase));
        }

        return query.Take(500).ToList();
    }

    public IReadOnlyList<DatabaseObjectSummary> GetAllTableSummaries()
    {
        return _catalog.Where(item => item.ObjectType == DatabaseObjectType.Table).ToList();
    }

    public DashboardOverview GetOverview()
    {
        return new DashboardOverview(
            _catalog.Count(item => item.ObjectType == DatabaseObjectType.Table),
            _catalog.Count(item => item.ObjectType == DatabaseObjectType.Column),
            _catalog.Count(item => item.ObjectType == DatabaseObjectType.View),
            _catalog.Count(item => item.ObjectType == DatabaseObjectType.StoredProcedure),
            _recentlyViewed,
            _topConnectedTables
        );
    }

    public TableInfo? GetTable(string schema, string table)
    {
        _tables.TryGetValue(TableId(schema, table), out var value);
        return value;
    }

    public IReadOnlyList<RelatedTableLink> GetRelatedTables(string schema, string table)
    {
        return GetTable(schema, table)?.RelatedTables ?? Array.Empty<RelatedTableLink>();
    }

    public IReadOnlyList<DependencyInfo> GetDependencies(string schema, string table)
    {
        return GetTable(schema, table)?.Dependencies ?? Array.Empty<DependencyInfo>();
    }

    public RelationshipGraph? GetRelationshipGraph(string schema, string table)
    {
        var focus = GetTable(schema, table);

        if (focus is null)
        {
            return null;
        }

        var nodes = new List<RelationshipGraphNode>
        {
            new(focus.Id, focus.Schema, focus.Name, true, "focus")
        };

        var edges = new List<RelationshipGraphEdge>();
        var inferred = new List<InferredRelationship>();

        foreach (var related in focus.RelatedTables)
        {
            var relatedId = TableId(related.Schema, related.Table);

            if (nodes.All(node => !node.Id.Equals(relatedId, StringComparison.OrdinalIgnoreCase)))
            {
                nodes.Add(new RelationshipGraphNode(
                    relatedId,
                    related.Schema,
                    related.Table,
                    false,
                    related.RelationshipType
                ));
            }

            var isReferencedBy = related.RelationshipType.Contains("Referenced by", StringComparison.OrdinalIgnoreCase);
            var fromId = isReferencedBy ? relatedId : focus.Id;
            var toId = isReferencedBy ? focus.Id : relatedId;
            var isInferred = related.RelationshipType.Contains("Inferred", StringComparison.OrdinalIgnoreCase);

            edges.Add(new RelationshipGraphEdge(
                fromId,
                toId,
                related.RelationshipType,
                related.Confidence,
                isInferred
            ));

            if (isInferred)
            {
                inferred.Add(new InferredRelationship(
                    focus.Schema,
                    focus.Name,
                    "candidate_key",
                    related.Schema,
                    related.Table,
                    "candidate_key",
                    related.Confidence,
                    related.Reason
                ));
            }
        }

        return new RelationshipGraph(focus.Id, nodes, edges, inferred);
    }

    public IReadOnlyList<DomainGroup> GetDomains() => _domains;

    private DatabaseObjectSummary FindCatalogById(string id)
    {
        return _catalog.First(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    private IReadOnlyList<DomainGroup> BuildDomains()
    {
        var domainDefinitions = new Dictionary<string, (string DisplayName, string Description, string[] Highlights)>(StringComparer.OrdinalIgnoreCase)
        {
            ["customers"] = (
                "Customers",
                "Identity and account-profile entities used across ordering and billing.",
                ["dbo.Customers", "reporting.vwCustomerOrderSummary"]
            ),
            ["orders"] = (
                "Orders",
                "Transactional order lifecycle from headers to line-level positions.",
                ["dbo.Orders", "dbo.OrderItems"]
            ),
            ["billing"] = (
                "Billing",
                "Invoice generation, settlement status, and financial document views.",
                ["billing.Invoices", "dbo.uspGenerateInvoice"]
            ),
            ["inventory"] = (
                "Inventory",
                "Product master data and demand context for stock planning.",
                ["inventory.Products", "inventory.vwProductDemandTrends"]
            ),
            ["users"] = (
                "Users",
                "Application identity and role-management synchronization routines.",
                ["security.Users", "security.uspSyncUsersFromHr"]
            ),
            ["audit"] = (
                "Audit",
                "Cross-cutting change history and retention operations.",
                ["audit.ChangeLog", "audit.uspArchiveChangeLog"]
            )
        };

        return domainDefinitions
            .Select(entry =>
            {
                var key = entry.Key;
                var definition = entry.Value;

                return new DomainGroup(
                    key,
                    definition.DisplayName,
                    definition.Description,
                    _tables.Values.Count(table => table.Domain.Equals(key, StringComparison.OrdinalIgnoreCase)),
                    _views.Count(view => view.Domain.Equals(key, StringComparison.OrdinalIgnoreCase)),
                    _procedures.Count(proc => proc.Domain.Equals(key, StringComparison.OrdinalIgnoreCase)),
                    definition.Highlights
                );
            })
            .ToList();
    }

    private static IReadOnlyList<TableInfo> CreateTables()
    {
        return
        [
            new TableInfo(
                "dbo.Customers",
                "dbo",
                "Customers",
                "Central customer master table used by order intake, billing and support workflows.",
                "customers",
                ["CustomerId"],
                [
                    new ColumnInfo("CustomerId", "int", false, "Surrogate customer key used inconsistently as either CustomerId or CustId in dependent tables."),
                    new ColumnInfo("CustomerNumber", "nvarchar(30)", false, "Business-facing customer number shared with external systems."),
                    new ColumnInfo("DisplayName", "nvarchar(200)", false, "Human-readable customer name shown in UI screens."),
                    new ColumnInfo("BillingAddressId", "int", true, "Optional pointer to legacy address structure; often null for historical rows."),
                    new ColumnInfo("CreatedUtc", "datetime2", false, "Creation timestamp generated by integration layer."),
                    new ColumnInfo("IsDeleted", "bit", false, "Soft-delete marker used by some but not all consumers.")
                ],
                [],
                [
                    new ForeignKeyInfo("FK_Orders_Customers", "dbo", "Orders", "CustomerId", "dbo", "Customers", "CustomerId"),
                    new ForeignKeyInfo("FK_Invoices_Customers", "billing", "Invoices", "CustomerId", "dbo", "Customers", "CustomerId")
                ],
                null,
                [
                    new RelatedTableLink("dbo", "Orders", "Referenced by", ConfidenceLevel.High, "Orders.CustomerId has an explicit FK to Customers.CustomerId."),
                    new RelatedTableLink("billing", "Invoices", "Referenced by", ConfidenceLevel.High, "Invoices.CustomerId is constrained to Customers.CustomerId."),
                    new RelatedTableLink("security", "Users", "Inferred", ConfidenceLevel.Low, "Customer ownership appears to be linked through naming conventions in custom views.")
                ],
                [
                    new DependencyInfo("reporting", "vwCustomerOrderSummary", DatabaseObjectType.View, "Reads", "Used by account overview dashboards."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Reads", "Invoice generation loads customer billing attributes.")
                ]
            ),
            new TableInfo(
                "dbo.Orders",
                "dbo",
                "Orders",
                "Order header table with lifecycle flags and billing release state transitions.",
                "orders",
                ["OrderId"],
                [
                    new ColumnInfo("OrderId", "bigint", false, "Primary order key."),
                    new ColumnInfo("CustomerId", "int", false, "References customer entity."),
                    new ColumnInfo("OrderDateUtc", "datetime2", false, "Date/time when order was created in source channel."),
                    new ColumnInfo("StatusCode", "nvarchar(20)", false, "Legacy short code for order state transitions."),
                    new ColumnInfo("BillingTypeId", "int", true, "Optional billing strategy key; no strict FK in older rows."),
                    new ColumnInfo("SellerId", "int", true, "Potential link to security.Users.UserId, not formally constrained."),
                    new ColumnInfo("Freigegeben", "bit", false, "Release indicator consumed by billing procedures.")
                ],
                [
                    new ForeignKeyInfo("FK_Orders_Customers", "dbo", "Orders", "CustomerId", "dbo", "Customers", "CustomerId")
                ],
                [
                    new ForeignKeyInfo("FK_OrderItems_Orders", "dbo", "OrderItems", "OrderId", "dbo", "Orders", "OrderId"),
                    new ForeignKeyInfo("FK_Invoices_Orders", "billing", "Invoices", "OrderId", "dbo", "Orders", "OrderId")
                ],
                null,
                [
                    new RelatedTableLink("dbo", "Customers", "References", ConfidenceLevel.High, "Orders.CustomerId has a direct FK into Customers."),
                    new RelatedTableLink("dbo", "OrderItems", "Referenced by", ConfidenceLevel.High, "OrderItems.OrderId depends on Orders.OrderId."),
                    new RelatedTableLink("billing", "Invoices", "Referenced by", ConfidenceLevel.High, "Invoices.OrderId maps to Orders.OrderId."),
                    new RelatedTableLink("security", "Users", "Inferred", ConfidenceLevel.Medium, "Orders.SellerId frequently matches Users.UserId values."),
                    new RelatedTableLink("audit", "ChangeLog", "Inferred", ConfidenceLevel.Medium, "ChangeLog.EntityId stores OrderId for order-related mutations.")
                ],
                [
                    new DependencyInfo("reporting", "vwCustomerOrderSummary", DatabaseObjectType.View, "Reads", "Used by customer success and account history screens."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Reads/Writes", "Procedure marks order as invoiced and inserts invoice rows.")
                ]
            ),
            new TableInfo(
                "dbo.OrderItems",
                "dbo",
                "OrderItems",
                "Order line positions containing product references and pricing snapshots.",
                "orders",
                ["OrderItemId"],
                [
                    new ColumnInfo("OrderItemId", "bigint", false, "Line-level surrogate key."),
                    new ColumnInfo("OrderId", "bigint", false, "FK to order header."),
                    new ColumnInfo("ProductId", "int", false, "FK to product master."),
                    new ColumnInfo("Quantity", "decimal(18,4)", false, "Ordered quantity."),
                    new ColumnInfo("UnitPrice", "decimal(18,2)", false, "Frozen unit price at order time."),
                    new ColumnInfo("CurrencyCode", "nvarchar(3)", false, "ISO currency code for money amounts.")
                ],
                [
                    new ForeignKeyInfo("FK_OrderItems_Orders", "dbo", "OrderItems", "OrderId", "dbo", "Orders", "OrderId"),
                    new ForeignKeyInfo("FK_OrderItems_Products", "dbo", "OrderItems", "ProductId", "inventory", "Products", "ProductId")
                ],
                [],
                null,
                [
                    new RelatedTableLink("dbo", "Orders", "References", ConfidenceLevel.High, "OrderItems.OrderId is a strict FK to Orders.OrderId."),
                    new RelatedTableLink("inventory", "Products", "References", ConfidenceLevel.High, "OrderItems.ProductId points to Products.ProductId."),
                    new RelatedTableLink("billing", "Invoices", "Inferred", ConfidenceLevel.Low, "Invoice detail expansion joins order lines by OrderId in reporting views.")
                ],
                [
                    new DependencyInfo("inventory", "vwProductDemandTrends", DatabaseObjectType.View, "Reads", "Demand trends aggregate quantity over time from order lines."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Reads", "Billing creation calculates invoice amount from line items.")
                ]
            ),
            new TableInfo(
                "billing.Invoices",
                "billing",
                "Invoices",
                "Billing document header storing invoice state, amount totals, and release metadata.",
                "billing",
                ["InvoiceId"],
                [
                    new ColumnInfo("InvoiceId", "bigint", false, "Invoice primary key."),
                    new ColumnInfo("OrderId", "bigint", false, "Reference to source order."),
                    new ColumnInfo("CustomerId", "int", false, "Reference to invoice recipient customer."),
                    new ColumnInfo("InvoiceNumber", "nvarchar(40)", false, "External accounting number."),
                    new ColumnInfo("AmountGross", "decimal(18,2)", false, "Gross amount of invoice in billing currency."),
                    new ColumnInfo("BillingStateCode", "nvarchar(20)", false, "Legacy status value for billing workflow."),
                    new ColumnInfo("GeneratedUtc", "datetime2", false, "Timestamp of procedure-generated document creation.")
                ],
                [
                    new ForeignKeyInfo("FK_Invoices_Orders", "billing", "Invoices", "OrderId", "dbo", "Orders", "OrderId"),
                    new ForeignKeyInfo("FK_Invoices_Customers", "billing", "Invoices", "CustomerId", "dbo", "Customers", "CustomerId")
                ],
                [],
                null,
                [
                    new RelatedTableLink("dbo", "Orders", "References", ConfidenceLevel.High, "Invoices.OrderId maps directly to Orders.OrderId."),
                    new RelatedTableLink("dbo", "Customers", "References", ConfidenceLevel.High, "Invoices.CustomerId maps directly to Customers.CustomerId."),
                    new RelatedTableLink("audit", "ChangeLog", "Inferred", ConfidenceLevel.Medium, "Invoice status changes are mirrored as ChangeLog entries.")
                ],
                [
                    new DependencyInfo("billing", "vwOutstandingInvoices", DatabaseObjectType.View, "Reads", "Outstanding exposure and overdue calculations."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Writes", "Primary writer of new invoice rows.")
                ]
            ),
            new TableInfo(
                "inventory.Products",
                "inventory",
                "Products",
                "Product master data with categorization and stock-planning hints.",
                "inventory",
                ["ProductId"],
                [
                    new ColumnInfo("ProductId", "int", false, "Surrogate key for product master."),
                    new ColumnInfo("ProductCode", "nvarchar(40)", false, "Business product identifier."),
                    new ColumnInfo("Name", "nvarchar(255)", false, "Display name used in customer-facing documents."),
                    new ColumnInfo("InventoryGroupCode", "nvarchar(20)", true, "Legacy grouping key, sparsely populated."),
                    new ColumnInfo("IsDiscontinued", "bit", false, "Marks products not orderable for new orders.")
                ],
                [],
                [
                    new ForeignKeyInfo("FK_OrderItems_Products", "dbo", "OrderItems", "ProductId", "inventory", "Products", "ProductId")
                ],
                null,
                [
                    new RelatedTableLink("dbo", "OrderItems", "Referenced by", ConfidenceLevel.High, "Order items carry ProductId as explicit FK."),
                    new RelatedTableLink("inventory", "StockLedger", "Inferred", ConfidenceLevel.Medium, "Stock ledger table appears in SQL traces with ProductCode joins.")
                ],
                [
                    new DependencyInfo("inventory", "vwProductDemandTrends", DatabaseObjectType.View, "Reads", "View combines products with aggregated order demand."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Reads", "Procedure resolves product tax category during invoicing.")
                ]
            ),
            new TableInfo(
                "security.Users",
                "security",
                "Users",
                "User account and identity table for operators, sellers, and service users.",
                "users",
                ["UserId"],
                [
                    new ColumnInfo("UserId", "int", false, "Internal user identifier."),
                    new ColumnInfo("LoginName", "nvarchar(120)", false, "Network login or SSO identity."),
                    new ColumnInfo("DisplayName", "nvarchar(200)", true, "User full name for audit readability."),
                    new ColumnInfo("DepartmentCode", "nvarchar(20)", true, "Mapped from HR feed."),
                    new ColumnInfo("IsActive", "bit", false, "Disabled users remain for historical references.")
                ],
                [],
                [],
                null,
                [
                    new RelatedTableLink("dbo", "Orders", "Inferred", ConfidenceLevel.Medium, "Orders.SellerId values overlap heavily with Users.UserId."),
                    new RelatedTableLink("audit", "ChangeLog", "Inferred", ConfidenceLevel.High, "ChangeLog.ChangedByUserId maps to Users.UserId pattern.")
                ],
                [
                    new DependencyInfo("security", "uspSyncUsersFromHr", DatabaseObjectType.StoredProcedure, "Writes", "HR sync process inserts and updates user records."),
                    new DependencyInfo("reporting", "vwCustomerOrderSummary", DatabaseObjectType.View, "Reads", "Seller attribution joins users by SellerId.")
                ]
            ),
            new TableInfo(
                "audit.ChangeLog",
                "audit",
                "ChangeLog",
                "Append-only event table capturing entity modifications from key services.",
                "audit",
                ["ChangeLogId"],
                [
                    new ColumnInfo("ChangeLogId", "bigint", false, "Monotonic event key."),
                    new ColumnInfo("EntityName", "nvarchar(200)", false, "Target table or aggregate name, often schema-qualified."),
                    new ColumnInfo("EntityId", "nvarchar(80)", false, "Entity identifier serialized as string."),
                    new ColumnInfo("ChangedByUserId", "int", true, "Likely foreign key to Users.UserId, but not constrained."),
                    new ColumnInfo("ChangedUtc", "datetime2", false, "UTC timestamp of mutation."),
                    new ColumnInfo("PayloadJson", "nvarchar(max)", true, "Snapshot or delta payload for investigation.")
                ],
                [],
                [],
                null,
                [
                    new RelatedTableLink("security", "Users", "Inferred", ConfidenceLevel.High, "ChangedByUserId values strongly match Users.UserId."),
                    new RelatedTableLink("dbo", "Orders", "Inferred", ConfidenceLevel.Medium, "EntityName + EntityId patterns indicate order state mutations."),
                    new RelatedTableLink("billing", "Invoices", "Inferred", ConfidenceLevel.Medium, "Invoice lifecycle transitions are consistently logged here.")
                ],
                [
                    new DependencyInfo("audit", "uspArchiveChangeLog", DatabaseObjectType.StoredProcedure, "Reads/Writes", "Moves old rows to archive segments."),
                    new DependencyInfo("dbo", "uspGenerateInvoice", DatabaseObjectType.StoredProcedure, "Writes", "Procedure appends billing event entries.")
                ]
            )
        ];
    }

    private static string TableId(string schema, string table) => $"{schema}.{table}";
}
