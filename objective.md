\# 🧠 Database Knowledge Portal — Objective



\## 🎯 Purpose



Build a modern internal web application that helps developers and stakeholders understand a large, poorly structured legacy SQL Server database.



The system must transform raw database metadata into clear, human-readable insights about:



\* Table purpose

\* Relationships (explicit and inferred)

\* Dependencies

\* Business domains

\* Data flow context



This is \*\*not\*\* a CRUD system and must remain \*\*read-only\*\*.



\---



\## 🚫 Non-Goals



\* Do not expose direct editing of the legacy database

\* Do not replicate the database schema as EF Core entities

\* Do not generate full ERD diagrams of the entire database

\* Do not build a generic admin panel

\* Do not over-engineer or introduce unnecessary complexity



\---



\## 🧩 Core Concept



The system models \*\*understanding\*\*, not the database itself.



Instead of mirroring the legacy schema, build a clean \*\*metadata abstraction layer\*\* that describes:



\* Structure

\* Relationships

\* Usage patterns

\* Meaning



\---



\## 🏗️ Architecture



\### Backend



\* ASP.NET Core (latest)

\* Minimal APIs

\* Read-only access to legacy database

\* Metadata extraction via SQL system views

\* Separate clean metadata model



\### Frontend



\* Angular (latest)

\* Standalone components

\* Feature-based architecture

\* Signals where useful

\* Modern UI with minimal dependencies



\---



\## 🧠 Core Metadata Model



The backend must define a clean abstraction layer:



\* `DatabaseObject`

\* `TableInfo`

\* `ColumnInfo`

\* `ForeignKeyInfo`

\* `DependencyInfo`

\* `InferredRelationship`

\* `DomainGroup`

\* `Annotation`



These models represent \*\*understanding\*\*, not raw schema duplication.



\---



\## 🔍 Core Features



\### 1. Catalog



Searchable list of:



\* Tables

\* Columns

\* Views

\* Stored procedures



Each object should be easily discoverable and filterable.



\---



\### 2. Table Details



Each table page must include:



\* Name + schema

\* Generated summary

\* Columns

\* Primary key

\* Foreign keys (in/out)

\* Related tables

\* Dependencies (views/procedures)

\* Row count (optional)

\* Notes / annotations



\---



\### 3. Relationship Explorer



\* Visualize \*\*local graph only\*\* (no full DB graph)

\* Show:



&#x20; \* Direct parents/children

&#x20; \* Inferred relationships

\* Support:



&#x20; \* Expand 1–2 levels

&#x20; \* Confidence indicators



\---



\### 4. Domain Explorer



Group database objects into logical domains such as:



\* Customers

\* Orders

\* Billing

\* Inventory

\* Users

\* Audit



Allow:



\* Auto-detection (initial)

\* Manual refinement (later)



\---



\### 5. Explanation Layer



The system should generate human-readable explanations:



\* What the table likely represents

\* How it fits into workflows

\* What depends on it

\* Whether it is transactional, lookup, join, history, or config



\---



\### 6. Search



Search must work across:



\* Object names

\* Column names

\* Annotations

\* SQL definitions (optional later)



\---



\## 🔗 Relationship Inference



Since legacy databases often lack proper constraints:



Infer relationships using:



\* Column naming patterns

\* Data types and shapes

\* Repeated joins in procedures/views

\* Index usage patterns

\* Table structure patterns



Each inferred relationship must include a \*\*confidence level\*\*:



\* High → real FK

\* Medium → repeated usage pattern

\* Low → heuristic match



\---



\## 📊 Table Classification



Each table should be categorized as:



\* Master

\* Transaction

\* Lookup

\* Join

\* History

\* Audit

\* Config

\* Staging

\* Unknown



\---



\## ⚡ Performance Strategy



\* Metadata extraction must not run on every request

\* Use background jobs or scheduled refresh

\* Cache results in a clean metadata store

\* Keep API responses fast and lightweight



\---



\## 🎨 UI/UX Principles



The UI must be:



\* Modern, minimal, and elegant

\* Dark mode first

\* Clean typography and spacing

\* Soft shadows and rounded corners

\* Subtle animations and transitions

\* Developer-tool aesthetic (Linear / Vercel / Notion style)



Avoid:



\* Clutter

\* Heavy enterprise UI

\* Overloaded screens



\---



\## 🧱 Main Screens



\### Dashboard



\* Overview cards

\* Recently viewed tables

\* Domain shortcuts

\* Quick search



\---



\### Catalog



\* Searchable object list

\* Filters by type

\* Clean table/list UI



\---



\### Table Details



\* Summary card

\* Columns section

\* Relationships section

\* Dependencies section

\* Notes section



\---



\### Relationship Explorer



\* Graph view

\* Side panel with details

\* Expandable nodes



\---



\### Domain Explorer



\* Domain cards

\* Object counts

\* Descriptions



\---



\## 🧪 Development Phases



\### Phase 1 — Foundation



\* Metadata extraction

\* Catalog page

\* Table details page

\* Basic relationship graph



\---



\### Phase 2 — Intelligence



\* Dependency analysis

\* Relationship inference

\* Table classification



\---



\### Phase 3 — Explanation



\* Generated summaries

\* Domain grouping

\* Annotation support



\---



\### Phase 4 — Knowledge System



\* Join path exploration

\* Impact analysis

\* Export capabilities



\---



\## 📌 Constraints



\* Read-only access to legacy DB

\* No destructive operations

\* Keep system simple and maintainable

\* Avoid unnecessary libraries

\* Prefer clarity over cleverness



\---



\## ✅ Success Criteria



The system should allow users to answer:



\* What does this table represent?

\* How are these two tables connected?

\* What depends on this object?

\* Which tables are central to the system?

\* Which parts of the DB are legacy or risky?



If these questions can be answered quickly, the system is successful.



\---



\## 🚀 Final Vision



A lightweight, elegant internal tool that transforms a chaotic database into a \*\*navigable, understandable system\*\*.



Not just a schema viewer — but a \*\*shared knowledge layer\*\* for the team.



