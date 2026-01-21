using System.Collections.Generic;
using Pulumi;
using Pulumi.AzureNative.DocumentDB;
using Pulumi.AzureNative.DocumentDB.Inputs;
using Pulumi.AzureNative.Insights;
using Pulumi.AzureNative.Web;
using Pulumi.AzureNative.Web.Inputs;

// Alias to resolve ambiguity between DocumentDB and Web namespaces
using DocumentDBCapabilityArgs = Pulumi.AzureNative.DocumentDB.Inputs.CapabilityArgs;

return await Deployment.RunAsync(() =>
{
    var config = new Config();
    
    // Configuration values (matching ARM template parameters)
    var appName = config.Require("appName");
    var location = config.Get("location") ?? "eastus";
    var appServicePlanSku = config.Get("appServicePlanSku") ?? "P1v2";
    var appServicePlanCapacity = config.GetInt32("appServicePlanCapacity") ?? 2;
    var cosmosDbAccountName = config.Require("cosmosDbAccountName");
    var cosmosDbDatabaseName = config.Get("cosmosDbDatabaseName") ?? "appdb";
    var cosmosDbContainerName = config.Get("cosmosDbContainerName") ?? "items";
    var containerImage = config.Get("containerImage") ?? "stefanprodan/podinfo:latest";
    var containerPort = config.GetInt32("containerPort") ?? 9898;
    var resourceGroupName = config.Require("resourceGroupName");
    var subscriptionId = config.Require("subscriptionId");
    
    // Derived names (matching ARM template variables)
    var appServicePlanName = $"{appName}-plan";
    var applicationInsightsName = $"{appName}-insights";

    // ============================================================
    // Cosmos DB Account
    // ============================================================
    var cosmosDbAccount = new DatabaseAccount("cosmosDbAccount", new DatabaseAccountArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = DatabaseAccountKind.GlobalDocumentDB,
        DatabaseAccountOfferType = DatabaseAccountOfferType.Standard,
        ConsistencyPolicy = new ConsistencyPolicyArgs
        {
            DefaultConsistencyLevel = DefaultConsistencyLevel.Session,
        },
        Locations = new[]
        {
            new LocationArgs
            {
                LocationName = location,
                FailoverPriority = 0,
                IsZoneRedundant = false,
            },
        },
        Capabilities = new[]
        {
            new DocumentDBCapabilityArgs
            {
                Name = "EnableServerless",
            },
        },
        EnableAutomaticFailover = false,
        EnableMultipleWriteLocations = false,
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}",
    });

    // ============================================================
    // Cosmos DB SQL Database
    // ============================================================
    var cosmosDbDatabase = new SqlResourceSqlDatabase("cosmosDbDatabase", new SqlResourceSqlDatabaseArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabaseName,
        Resource = new SqlDatabaseResourceArgs
        {
            Id = cosmosDbDatabaseName,
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}",
        DependsOn = { cosmosDbAccount },
    });

    // ============================================================
    // Cosmos DB SQL Container
    // ============================================================
    var cosmosDbContainer = new SqlResourceSqlContainer("cosmosDbContainer", new SqlResourceSqlContainerArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabaseName,
        ContainerName = cosmosDbContainerName,
        Resource = new SqlContainerResourceArgs
        {
            Id = cosmosDbContainerName,
            PartitionKey = new ContainerPartitionKeyArgs
            {
                Paths = new[] { "/id" },
                Kind = PartitionKind.Hash,
            },
            IndexingPolicy = new IndexingPolicyArgs
            {
                IndexingMode = IndexingMode.Consistent,
                Automatic = true,
                IncludedPaths = new[]
                {
                    new IncludedPathArgs
                    {
                        Path = "/*",
                    },
                },
                ExcludedPaths = new[]
                {
                    new ExcludedPathArgs
                    {
                        Path = "/\"_etag\"/?",
                    },
                },
            },
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}/containers/{cosmosDbContainerName}",
        DependsOn = { cosmosDbDatabase },
    });

    // ============================================================
    // Application Insights
    // ============================================================
    var appInsights = new Component("appInsights", new ComponentArgs
    {
        ResourceName = applicationInsightsName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "web",
        ApplicationType = ApplicationType.Web,
        RetentionInDays = 90,
        PublicNetworkAccessForIngestion = PublicNetworkAccessType.Enabled,
        PublicNetworkAccessForQuery = PublicNetworkAccessType.Enabled,
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/microsoft.insights/components/{applicationInsightsName}",
    });

    // ============================================================
    // App Service Plan
    // ============================================================
    var appServicePlan = new AppServicePlan("appServicePlan", new AppServicePlanArgs
    {
        Name = appServicePlanName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "linux",
        Reserved = true,
        Sku = new SkuDescriptionArgs
        {
            Name = appServicePlanSku,
            Capacity = appServicePlanCapacity,
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/serverfarms/{appServicePlanName}",
    });

    // ============================================================
    // Web App
    // ============================================================
    var webApp = new WebApp("webApp", new WebAppArgs
    {
        Name = appName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "app,linux,container",
        ServerFarmId = appServicePlan.Id,
        HttpsOnly = true,
        SiteConfig = new SiteConfigArgs
        {
            LinuxFxVersion = $"DOCKER|{containerImage}",
            AlwaysOn = true,
            Http20Enabled = true,
            MinTlsVersion = SupportedTlsVersions.SupportedTlsVersions_1_2,
            FtpsState = FtpsState.Disabled,
            HealthCheckPath = "/healthz",
            AutoHealEnabled = true,
            AutoHealRules = new AutoHealRulesArgs
            {
                Triggers = new AutoHealTriggersArgs
                {
                    StatusCodes = new[]
                    {
                        new StatusCodesBasedTriggerArgs
                        {
                            Status = 500,
                            SubStatus = 0,
                            Count = 10,
                            TimeInterval = "00:05:00",
                        },
                    },
                },
                Actions = new AutoHealActionsArgs
                {
                    ActionType = AutoHealActionType.Recycle,
                },
            },
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}",
        DependsOn = { appServicePlan, appInsights, cosmosDbAccount },
    });

    // Get Cosmos DB keys for app settings
    var cosmosDbKeys = ListDatabaseAccountKeys.Invoke(new ListDatabaseAccountKeysInvokeArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
    });

    // ============================================================
    // Web App Application Settings
    // ============================================================
    var webAppSettings = new WebAppApplicationSettings("webAppSettings", new WebAppApplicationSettingsArgs
    {
        Name = appName,
        ResourceGroupName = resourceGroupName,
        Properties = 
        {
            { "WEBSITES_ENABLE_APP_SERVICE_STORAGE", "false" },
            { "DOCKER_REGISTRY_SERVER_URL", "https://index.docker.io" },
            { "WEBSITES_PORT", containerPort.ToString() },
            { "APPINSIGHTS_INSTRUMENTATIONKEY", appInsights.InstrumentationKey },
            { "APPLICATIONINSIGHTS_CONNECTION_STRING", appInsights.ConnectionString },
            { "COSMOS_DB_ENDPOINT", cosmosDbAccount.DocumentEndpoint },
            { "COSMOS_DB_KEY", cosmosDbKeys.Apply(k => k.PrimaryMasterKey) },
            { "COSMOS_DB_DATABASE", cosmosDbDatabaseName },
            { "COSMOS_DB_CONTAINER", cosmosDbContainerName },
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}/config/appsettings",
        DependsOn = { webApp },
    });

    // ============================================================
    // Outputs (matching ARM template outputs)
    // ============================================================
    return new Dictionary<string, object?>
    {
        ["webAppUrl"] = webApp.DefaultHostName.Apply(h => $"https://{h}"),
        ["webAppName"] = webApp.Name,
        ["cosmosDbEndpoint"] = cosmosDbAccount.DocumentEndpoint,
        ["applicationInsightsKey"] = appInsights.InstrumentationKey,
    };
});
