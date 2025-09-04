#region Copyright
//=======================================================================================
// Microsoft Azure Customer Advisory Team
//
// This sample is supplemental to the technical guidance published on my personal
// blog at http://blogs.msdn.com/b/paolos/.
//
// Author: Paolo Salvatori
//=======================================================================================
// Copyright (c) Microsoft Corporation. All rights reserved.
//
// LICENSED UNDER THE APACHE LICENSE, VERSION 2.0 (THE "LICENSE"); YOU MAY NOT USE THESE
// FILES EXCEPT IN COMPLIANCE WITH THE LICENSE. YOU MAY OBTAIN A COPY OF THE LICENSE AT
// http://www.apache.org/licenses/LICENSE-2.0
// UNLESS REQUIRED BY APPLICABLE LAW OR AGREED TO IN WRITING, SOFTWARE DISTRIBUTED UNDER THE
// LICENSE IS DISTRIBUTED ON AN "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY
// KIND, EITHER EXPRESS OR IMPLIED. SEE THE LICENSE FOR THE SPECIFIC LANGUAGE GOVERNING
// PERMISSIONS AND LIMITATIONS UNDER THE LICENSE.
//=======================================================================================
#endregion

#region Using Directives
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.Resources;
using Azure.ResourceManager.ServiceBus;
using Azure.ResourceManager.ServiceBus.Models;
#endregion

namespace ServiceBusExplorer.Helpers
{
    /// <summary>
    /// Helper class for Azure Identity authentication and Service Bus namespace discovery
    /// </summary>
    public class AzureIdentityHelper
    {
        #region Private Constants
        private const string ServiceBusResourceType = "Microsoft.ServiceBus/namespaces";
        private const string ServiceBusEndpointFormat = "https://{0}.servicebus.windows.net/";
        #endregion

        #region Public Methods

        /// <summary>
        /// Creates an InteractiveBrowserCredential for Azure authentication
        /// </summary>
        /// <param name="tenantId">Optional tenant ID to restrict authentication to a specific tenant</param>
        /// <returns>TokenCredential for Azure authentication</returns>
        public TokenCredential CreateInteractiveBrowserCredential(string tenantId = null)
        {
            var options = new InteractiveBrowserCredentialOptions();

            if (!string.IsNullOrWhiteSpace(tenantId))
            {
                options.TenantId = tenantId;
            }

            // Enable secure persistent token cache so user isn't prompted every launch.
            options.TokenCachePersistenceOptions = new TokenCachePersistenceOptions
            {
                Name = "ServiceBusExplorer",
#if DEBUG
                // Keep encrypted store; do NOT set UnsafeAllowUnencryptedStorage in production.
                // UnsafeAllowUnencryptedStorage = true
#endif
            };

            return new InteractiveBrowserCredential(options);
        }

        /// <summary>
        /// Discovers Service Bus namespaces that the authenticated user has access to
        /// </summary>
        /// <param name="credential">The Azure credential to use for authentication</param>
        /// <returns>List of Service Bus namespace information</returns>
        public async Task<List<ServiceBusNamespaceInfo>> DiscoverServiceBusNamespacesAsync(TokenCredential credential)
        {
            var namespaces = new List<ServiceBusNamespaceInfo>();

            try
            {
                var armClient = new ArmClient(credential);
                
                // Get all subscriptions the user has access to
                await foreach (var subscription in armClient.GetSubscriptions().GetAllAsync())
                {
                    try
                    {
                        // Get all Service Bus namespaces in this subscription
                        await foreach (var serviceBusNamespace in subscription.GetServiceBusNamespacesAsync())
                        {
                            var namespaceInfo = new ServiceBusNamespaceInfo
                            {
                                Name = serviceBusNamespace.Data.Name,
                                ResourceGroup = serviceBusNamespace.Data.Id.ResourceGroupName,
                                SubscriptionId = serviceBusNamespace.Data.Id.SubscriptionId,
                                Location = serviceBusNamespace.Data.Location.ToString(),
                                Endpoint = string.Format(ServiceBusEndpointFormat, serviceBusNamespace.Data.Name),
                                Sku = serviceBusNamespace.Data.Sku,
                                ResourceId = serviceBusNamespace.Data.Id.ToString()
                            };

                            namespaces.Add(namespaceInfo);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log the error but continue with other subscriptions
                        // In a real implementation, you'd want to use proper logging
                        System.Diagnostics.Debug.WriteLine($"Error accessing subscription {subscription.Data.SubscriptionId}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Log the error and rethrow
                System.Diagnostics.Debug.WriteLine($"Error during namespace discovery: {ex.Message}");
                throw;
            }

            return namespaces.OrderBy(n => n.Name).ToList();
        }

        /// <summary>
        /// Validates that the authenticated user has access to the specified Service Bus namespace
        /// </summary>
        /// <param name="credential">The Azure credential to use for authentication</param>
        /// <param name="namespaceName">Name of the Service Bus namespace</param>
        /// <param name="subscriptionId">Subscription ID containing the namespace</param>
        /// <param name="resourceGroupName">Resource group containing the namespace</param>
        /// <returns>True if access is valid, false otherwise</returns>
        public async Task<bool> ValidateAccessAsync(TokenCredential credential, string namespaceName, 
            string subscriptionId = null, string resourceGroupName = null)
        {
            try
            {
                var armClient = new ArmClient(credential);

                if (!string.IsNullOrWhiteSpace(subscriptionId) && !string.IsNullOrWhiteSpace(resourceGroupName))
                {
                    // Direct access using known subscription and resource group
                    var subscriptionResourceId = $"/subscriptions/{subscriptionId}";
                    var subscription = armClient.GetSubscriptionResource(ResourceIdentifier.Parse(subscriptionResourceId));
                    var resourceGroup = await subscription.GetResourceGroupAsync(resourceGroupName);
                    var serviceBusNamespace = await resourceGroup.Value.GetServiceBusNamespaceAsync(namespaceName);
                    
                    return serviceBusNamespace != null;
                }
                else
                {
                    // Search across accessible subscriptions
                    await foreach (var subscription in armClient.GetSubscriptions().GetAllAsync())
                    {
                        try
                        {
                            await foreach (var serviceBusNamespace in subscription.GetServiceBusNamespacesAsync())
                            {
                                if (serviceBusNamespace.Data.Name.Equals(namespaceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    return true;
                                }
                            }
                        }
                        catch
                        {
                            // Continue searching other subscriptions if this one fails
                            continue;
                        }
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error validating access to namespace {namespaceName}: {ex.Message}");
                return false;
            }
        }

        #endregion
    }

    /// <summary>
    /// Information about a discovered Service Bus namespace
    /// </summary>
    public class ServiceBusNamespaceInfo
    {
        /// <summary>
        /// Name of the Service Bus namespace
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Resource group containing the namespace
        /// </summary>
        public string ResourceGroup { get; set; }

        /// <summary>
        /// Subscription ID containing the namespace
        /// </summary>
        public string SubscriptionId { get; set; }

        /// <summary>
        /// Azure region where the namespace is located
        /// </summary>
        public string Location { get; set; }

        /// <summary>
        /// Service Bus endpoint URL
        /// </summary>
        public string Endpoint { get; set; }

        /// <summary>
        /// Service Bus SKU information
        /// </summary>
        public ServiceBusSku Sku { get; set; }

        /// <summary>
        /// Full Azure Resource ID
        /// </summary>
        public string ResourceId { get; set; }

        /// <summary>
        /// Display name for UI purposes
        /// </summary>
        public string DisplayName => $"{Name} ({ResourceGroup} - {Location})";

        /// <summary>
        /// Returns the connection endpoint for this namespace
        /// </summary>
        /// <returns>Service Bus connection endpoint</returns>
        public string GetConnectionEndpoint()
        {
            return Endpoint;
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }
}
