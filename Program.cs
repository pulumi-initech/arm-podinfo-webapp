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
    var appServicePlanSku = config.Get("appServicePlanSku") ?? "P1v2";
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
            DefaultConsistencyLevel = DefaultConsistencyLevel.Session,
            MaxIntervalInSeconds = 5,
            MaxStalenessPrefix = 100
        },
        Locations = new[]
        {
            new LocationArgs
            {
                LocationName = "East US",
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
        EnableMultipleWriteLocations = false,
        // Azure defaults
        MinimalTlsVersion = MinimalTlsVersion.Tls12,
        PublicNetworkAccess = PublicNetworkAccess.Enabled,
        NetworkAclBypass = NetworkAclBypass.None,
        IsVirtualNetworkFilterEnabled = false,
        DisableKeyBasedMetadataWriteAccess = false,
        DisableLocalAuth = false,
        EnableAnalyticalStorage = false,
        EnableFreeTier = false,
        EnablePartitionMerge = false
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}",
        IgnoreChanges = { "analyticalStorageConfiguration", "backupPolicy", "defaultIdentity", "identity" }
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
            },
            ConflictResolutionPolicy = new ConflictResolutionPolicyArgs
            {
                Mode = ConflictResolutionMode.LastWriterWins,
                ConflictResolutionPath = "/_ts",
                ConflictResolutionProcedure = ""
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
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Insights/components/{applicationInsightsName}",
        IgnoreChanges = { "flowType", "requestSource", "workspaceResourceId" }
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
            Tier = "PremiumV2",
            Size = "P1v2",
            Family = "Pv2",
            Capacity = appServicePlanCapacity
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/serverFarms/{appServicePlanName}",
        IgnoreChanges = { "elasticScaleEnabled", "isSpot", "maximumElasticWorkerCount", "targetWorkerCount", "targetWorkerSizeId" }
    });

    // Get Cosmos DB keys for app settings
    var cosmosDbKeys = ListDatabaseAccountKeys.Invoke(new ListDatabaseAccountKeysInvokeArgs
    {
        AccountName = cosmosDbAccount.Name,
        ResourceGroupName = resourceGroupName
    });

    // Web App - use WebAppApplicationSettings separately to avoid replacement
    var webApp = new WebApp("webApp", new WebAppArgs
    {
        Name = appName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "app,linux,container",
        ServerFarmId = appServicePlan.Id,
        Reserved = true,
        HttpsOnly = true,
        ClientAffinityEnabled = true,
        ClientCertEnabled = false,
        ClientCertMode = ClientCertMode.Required,
        Enabled = true,
        HostNamesDisabled = false,
        RedundancyMode = RedundancyMode.None,
        StorageAccountRequired = false,
        KeyVaultReferenceIdentity = "SystemAssigned",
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
                    PrivateBytesInKB = 0,
                    StatusCodes = new[]
                    {
                        new StatusCodesBasedTriggerArgs
                        {
                            Status = 500,
                            SubStatus = 0,
                            Win32Status = 0,
                            Count = 10,
                            TimeInterval = "00:05:00",
                            Path = ""
                        }
                    }
                },
                Actions = new AutoHealActionsArgs
                {
                    ActionType = AutoHealActionType.Recycle,
                    MinProcessExecutionTime = "00:00:00"
                }
            },
            AcrUseManagedIdentityCreds = false,
            AppCommandLine = "",
            DetailedErrorLoggingEnabled = false,
            HttpLoggingEnabled = false,
            LoadBalancing = SiteLoadBalancing.LeastRequests,
            LogsDirectorySizeLimit = 35,
            ManagedPipelineMode = ManagedPipelineMode.Integrated,
            NetFrameworkVersion = "v4.0",
            NumberOfWorkers = 1,
            PreWarmedInstanceCount = 0,
            RemoteDebuggingEnabled = false,
            RequestTracingEnabled = false,
            ScmIpSecurityRestrictionsUseMain = false,
            ScmMinTlsVersion = SupportedTlsVersions.SupportedTlsVersions_1_2,
            ScmType = ScmType.None,
            Use32BitWorkerProcess = true,
            VnetRouteAllEnabled = false,
            WebSocketsEnabled = false
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}",
        IgnoreChanges = { 
            "containerSize", 
            "customDomainVerificationId", 
            "dailyMemoryTimeQuota", 
            "hostNameSslStates",
            "serverFarmId", // Azure returns lowercase 'serverfarms' vs Pulumi's 'serverFarms'
            "siteConfig.defaultDocuments",
            "siteConfig.ipSecurityRestrictions",
            "siteConfig.scmIpSecurityRestrictions",
            "siteConfig.virtualApplications",
            "siteConfig.publishingUsername",
            "siteConfig.elasticWebAppScaleLimit",
            "siteConfig.functionsRuntimeScaleMonitoringEnabled",
            "siteConfig.minimumElasticInstanceCount",
            "siteConfig.nodeVersion",
            "siteConfig.phpVersion",
            "siteConfig.powerShellVersion",
            "siteConfig.pythonVersion",
            "siteConfig.vnetName",
            "siteConfig.vnetPrivatePortsCount",
            "vnetContentShareEnabled",
            "vnetImagePullEnabled",
            "vnetRouteAllEnabled"
        }
    });

    // Web App Application Settings (separate resource for app settings)
    var webAppSettings = new WebAppApplicationSettings("webAppSettings", new WebAppApplicationSettingsArgs
    {
        Name = webApp.Name,
        ResourceGroupName = resourceGroupName,
        Properties = 
        {
            { "WEBSITES_ENABLE_APP_SERVICE_STORAGE", "false" },
            { "DOCKER_REGISTRY_SERVER_URL", "https://index.docker.io" },
            { "WEBSITES_PORT", containerPort.ToString() },
            { "APPINSIGHTS_INSTRUMENTATIONKEY", appInsights.InstrumentationKey },
            { "APPLICATIONINSIGHTS_CONNECTION_STRING", appInsights.ConnectionString },
            { "COSMOS_DB_ENDPOINT", cosmosDbAccount.DocumentEndpoint },
            { "COSMOS_DB_KEY", cosmosDbKeys.Apply(k => k.PrimaryMasterKey ?? "") },
            { "COSMOS_DB_DATABASE", cosmosDbDatabaseName },
            { "COSMOS_DB_CONTAINER", cosmosDbContainerName }
        }
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/32b9cb2e-69be-4040-80a6-02cd6b2cc5ec/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}/config/appsettings",
        DependsOn = { webApp }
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
