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
    
    // Configuration parameters (matching ARM template parameters)
    var appName = config.Require("appName");
    var location = config.Require("location");
    var appServicePlanSku = config.Get("appServicePlanSku") ?? "P1V2";
    var appServicePlanCapacity = config.GetInt32("appServicePlanCapacity") ?? 2;
    var cosmosDbAccountName = config.Require("cosmosDbAccountName");
    var cosmosDbDatabaseName = config.Get("cosmosDbDatabaseName") ?? "appdb";
    var cosmosDbContainerName = config.Get("cosmosDbContainerName") ?? "items";
    var containerImage = config.Get("containerImage") ?? "stefanprodan/podinfo:latest";
    var containerPort = config.GetInt32("containerPort") ?? 9898;
    var resourceGroupName = config.Require("resourceGroupName");
    
    // Derived names (matching ARM template variables)
    var appServicePlanName = $"{appName}-plan";
    var applicationInsightsName = $"{appName}-insights";

    // Cosmos DB Account
    var cosmosDbAccount = new DatabaseAccount("cosmosDbAccount", new DatabaseAccountArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = DatabaseAccountKind.GlobalDocumentDB,
        DatabaseAccountOfferType = DatabaseAccountOfferType.Standard,
        ConsistencyPolicy = new ConsistencyPolicyArgs
        {
            DefaultConsistencyLevel = DefaultConsistencyLevel.Session
        },
        Locations = new[]
        {
            new LocationArgs
            {
                LocationName = location,
                FailoverPriority = 0,
                IsZoneRedundant = false
            }
        },
        Capabilities = new[]
        {
            new DocumentDBCapabilityArgs
            {
                Name = "EnableServerless"
            }
        },
        EnableAutomaticFailover = false,
        EnableMultipleWriteLocations = false
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}"
    });

    // Cosmos DB SQL Database
    var cosmosDbDatabase = new SqlResourceSqlDatabase("cosmosDbDatabase", new SqlResourceSqlDatabaseArgs
    {
        AccountName = cosmosDbAccount.Name,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabaseName,
        Resource = new SqlDatabaseResourceArgs
        {
            Id = cosmosDbDatabaseName
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}"
    });

    // Cosmos DB SQL Container
    var cosmosDbContainer = new SqlResourceSqlContainer("cosmosDbContainer", new SqlResourceSqlContainerArgs
    {
        AccountName = cosmosDbAccount.Name,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabase.Name,
        ContainerName = cosmosDbContainerName,
        Resource = new SqlContainerResourceArgs
        {
            Id = cosmosDbContainerName,
            PartitionKey = new ContainerPartitionKeyArgs
            {
                Paths = new[] { "/id" },
                Kind = PartitionKind.Hash
            },
            IndexingPolicy = new IndexingPolicyArgs
            {
                IndexingMode = IndexingMode.Consistent,
                Automatic = true,
                IncludedPaths = new[]
                {
                    new IncludedPathArgs
                    {
                        Path = "/*"
                    }
                },
                ExcludedPaths = new[]
                {
                    new ExcludedPathArgs
                    {
                        Path = "/\"_etag\"/?"
                    }
                }
            }
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}/containers/{cosmosDbContainerName}"
    });

    // Application Insights
    var appInsights = new Component("appInsights", new ComponentArgs
    {
        ResourceName = applicationInsightsName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "web",
        ApplicationType = ApplicationType.Web,
        RetentionInDays = 90,
        PublicNetworkAccessForIngestion = PublicNetworkAccessType.Enabled,
        PublicNetworkAccessForQuery = PublicNetworkAccessType.Enabled
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Insights/components/{applicationInsightsName}"
    });

    // App Service Plan (Linux)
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
            Capacity = appServicePlanCapacity
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/serverFarms/{appServicePlanName}"
    });

    // Get Cosmos DB keys for app settings
    var cosmosDbKeys = ListDatabaseAccountKeys.Invoke(new ListDatabaseAccountKeysInvokeArgs
    {
        AccountName = cosmosDbAccount.Name,
        ResourceGroupName = resourceGroupName
    });

    // Web App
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
                            TimeInterval = "00:05:00"
                        }
                    }
                },
                Actions = new AutoHealActionsArgs
                {
                    ActionType = AutoHealActionType.Recycle
                }
            },
            AppSettings = new[]
            {
                new NameValuePairArgs { Name = "WEBSITES_ENABLE_APP_SERVICE_STORAGE", Value = "false" },
                new NameValuePairArgs { Name = "DOCKER_REGISTRY_SERVER_URL", Value = "https://index.docker.io" },
                new NameValuePairArgs { Name = "WEBSITES_PORT", Value = containerPort.ToString() },
                new NameValuePairArgs { Name = "APPINSIGHTS_INSTRUMENTATIONKEY", Value = appInsights.InstrumentationKey },
                new NameValuePairArgs { Name = "APPLICATIONINSIGHTS_CONNECTION_STRING", Value = appInsights.ConnectionString },
                new NameValuePairArgs { Name = "COSMOS_DB_ENDPOINT", Value = cosmosDbAccount.DocumentEndpoint },
                new NameValuePairArgs { Name = "COSMOS_DB_KEY", Value = cosmosDbKeys.Apply(k => k.PrimaryMasterKey ?? "") },
                new NameValuePairArgs { Name = "COSMOS_DB_DATABASE", Value = cosmosDbDatabaseName },
                new NameValuePairArgs { Name = "COSMOS_DB_CONTAINER", Value = cosmosDbContainerName }
            }
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}"
    });

    // Outputs (matching ARM template outputs)
    return new Dictionary<string, object?>
    {
        ["webAppUrl"] = Output.Format($"https://{webApp.DefaultHostName}"),
        ["webAppName"] = webApp.Name,
        ["cosmosDbEndpoint"] = cosmosDbAccount.DocumentEndpoint,
        ["applicationInsightsKey"] = appInsights.InstrumentationKey
    };
});
