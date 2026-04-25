# Database Knowledge Portal

Read-only internal portal to explain and document a large legacy SQL Server schema.

## Stack

- Frontend: Angular 21, standalone components, signals, SCSS
- Backend: ASP.NET Core Minimal APIs (.NET 10)
- Data model: clean metadata model, not a mirror of legacy DB entities
- Data source: SQL Server metadata discovery via Dapper (read-only)

## Solution Layout

- `backend/DbKnowledgePortal.Api`: minimal API with modular endpoints and SQL metadata services
- `frontend/db-knowledge-portal-web`: Angular app with feature-based folders and modern dark UI

## Metadata Provider

The backend uses `SqlServerMetadataCatalogService` and loads metadata from SQL Server system catalogs:

- schemas and tables
- columns
- primary and foreign keys
- basic indexes
- views and stored procedures
- dependencies via `sys.sql_expression_dependencies`

Results are cached in memory using a snapshot cache (`IMemoryCache`) to avoid repeated metadata scans.

Configuration keys:

- `ConnectionStrings:CampusNetCorporate` (preferred)
- `ConnectionStrings:LegacySqlServer` (compatibility alias)
- `MetadataCatalog:ConnectionStringName`
- `MetadataCatalog:CacheDurationSeconds`

## API Endpoints

- `GET /api/catalog`
- `GET /api/catalog/overview`
- `GET /api/tables/{schema}/{table}`
- `GET /api/tables/{schema}/{table}/explanation`
- `GET /api/tables/{schema}/{table}/related`
- `GET /api/tables/{schema}/{table}/dependencies`
- `GET /api/relationships/{schema}/{table}`
- `GET /api/domains`
- `GET /api/annotations/{objectId}`
- `POST /api/annotations/{objectId}`
- `GET /api/annotations/{schema}/{table}`
- `POST /api/annotations/{schema}/{table}`
- `PUT /api/annotations/{schema}/{table}/{annotationId}`
- `DELETE /api/annotations/{schema}/{table}/{annotationId}`
- `GET /api/cross-layer/`
- `GET /api/cross-layer/api-endpoints`
- `GET /api/cross-layer/xml-documents`
- `GET /api/cross-layer/xml-bindings`
- `GET /api/cross-layer/links`
- `GET /api/cross-layer/chains/high-confidence`

## Cross-Layer Mapping Foundation

Cross-layer discovery is deterministic and additive. It scans:

- API source files under `CrossLayerMapping:ApiSourcePath`
- XML/config files under `CrossLayerMapping:XmlSourcePath`

It publishes:

- API endpoint metadata (route/handler/DTO/service references)
- XML document and binding metadata (identifiers, fields, commands, labels)
- Data flow links (`DB object -> API endpoint/service -> XML file/binding`) when deterministic matches exist

No additional database connections are introduced. DB object matching reuses the existing SQL metadata provider (`IMetadataCatalogService.GetAllTableSummaries`).

Focused chain export query options:

- `minimumConfidence=High|Medium|Low` (default `High`)
- `groupBy=none|db|api` (default `none`)

The chain export returns only full chains containing all three layers (`DB object + API endpoint + XML document/binding`) and includes deterministic source/confidence/reason per link.

## Persisted Annotations

Annotations are stored in a separate SQLite database (never in the legacy SQL Server database).

Supported fields:

- schema
- tableName
- title
- description
- notes
- domain
- isDeprecated
- tags

### Setup and Migrations

- Configure `AnnotationStore:ConnectionString` in appsettings (default uses local `App_Data` path).
- On application startup, the annotation table and indexes are created automatically if missing.
- Schema setup is idempotent and safe to run repeatedly.
- Existing legacy annotation route (`/api/annotations/{objectId}`) is retained for compatibility.

### Validation Rules

- `schema` and `table` are required and limited to 128 chars.
- `title` is required and limited to 200 chars.
- `description` max 2000 chars.
- `notes` max 8000 chars.
- `domain` max 120 chars.
- up to 25 tags, each max 40 chars.

## Relationship Confidence Scoring

Deterministic scoring rules are applied in the SQL metadata provider and exposed directly in API payloads.

Classification:

- High: explicit foreign key constraints from `sys.foreign_keys` (`source=ForeignKey`, score ~95)
- Medium: dependency co-usage from `sys.sql_expression_dependencies` (tables co-referenced by the same SQL objects)
- Low: naming heuristics (e.g., `CustomerId` style column-to-key patterns without real constraints)

Real and inferred links are intentionally isolated:

- `relatedTables` contains FK-backed relationships
- `inferredRelationships` contains deterministic inferred links only
- Relationship graph edges expose `inferred`, `source`, `confidence`, `confidenceScore`, and `reason`

## Deterministic Explanation Panel

Table details now include an additive `explanation` payload, generated from metadata only (no AI/LLM generation).

Explanation payload includes:

- likely representation statement
- table classification (`Master`, `Transaction`, `Lookup`, `Join`, `History`, `Audit`, `Config`, `Staging`, `Unknown`)
- classification reasons
- connectivity role (`Central`, `Peripheral`, `LegacyRisky`) with reasons
- connection summary and top connected tables
- warning flags derived from metadata and annotations
- metadata-driven badges

Warnings currently include deterministic checks such as:

- missing primary key metadata
- deprecated annotation flags
- duplicate/redundant usage signals in annotation tags/text
- heavy low-confidence heuristic linking

## Run

### Backend

1. `cd backend/DbKnowledgePortal.Api`
2. `dotnet run`

API base URL defaults to `http://localhost:5014` in development.

### Frontend

1. `cd frontend/db-knowledge-portal-web`
2. `npm install`
3. `npm start`

Frontend URL defaults to `http://localhost:4200`.
