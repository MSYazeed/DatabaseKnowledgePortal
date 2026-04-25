using System.Text.Json.Serialization;
using DbKnowledgePortal.Api.Modules.Annotations;
using DbKnowledgePortal.Api.Modules.Catalog;
using DbKnowledgePortal.Api.Modules.CrossLayer;
using DbKnowledgePortal.Api.Modules.Domains;
using DbKnowledgePortal.Api.Modules.Relationships;
using DbKnowledgePortal.Api.Modules.Tables;
using DbKnowledgePortal.Api.Modules.Workflows;
using DbKnowledgePortal.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
	options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddMemoryCache();

builder.Services.Configure<MetadataCatalogOptions>(
	builder.Configuration.GetSection(MetadataCatalogOptions.SectionName));
builder.Services.Configure<AnnotationStoreOptions>(
	builder.Configuration.GetSection(AnnotationStoreOptions.SectionName));
builder.Services.Configure<CrossLayerMappingOptions>(
	builder.Configuration.GetSection(CrossLayerMappingOptions.SectionName));
builder.Services.Configure<WorkflowDiscoveryOptions>(
	builder.Configuration.GetSection(WorkflowDiscoveryOptions.SectionName));

builder.Services.AddCors(options =>
{
	options.AddPolicy("frontend", policy =>
	{
		policy.WithOrigins("http://localhost:4200")
			.AllowAnyHeader()
			.AllowAnyMethod();
	});
});

builder.Services.AddSingleton<IMetadataCatalogService, SqlServerMetadataCatalogService>();
builder.Services.AddSingleton<IAnnotationService, SqliteAnnotationService>();
builder.Services.AddSingleton<ITableExplanationService, DeterministicTableExplanationService>();
builder.Services.AddSingleton<ICrossLayerMappingService, FileSystemCrossLayerMappingService>();
builder.Services.AddSingleton<ICrossLayerChainExportService, CrossLayerChainExportService>();
builder.Services.AddSingleton<IWorkflowDiscoveryService, DeterministicWorkflowDiscoveryService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
	app.UseSwagger();
	app.UseSwaggerUI();
}

app.UseCors("frontend");

if (!app.Environment.IsDevelopment())
{
	app.UseHttpsRedirection();
}

app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapCatalogEndpoints();
app.MapTableEndpoints();
app.MapRelationshipEndpoints();
app.MapDomainEndpoints();
app.MapAnnotationEndpoints();
app.MapCrossLayerEndpoints();
app.MapWorkflowEndpoints();

app.Run();
