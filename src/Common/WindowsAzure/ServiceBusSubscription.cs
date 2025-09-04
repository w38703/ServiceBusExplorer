using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.ServiceBus;
using Microsoft.ServiceBus.Messaging;
using ServiceBusExplorer.Enums;
using ServiceBusExplorer.Helpers;
using Azure.Messaging.ServiceBus.Administration;
using LegacyEntityStatus = Microsoft.ServiceBus.Messaging.EntityStatus;
using ModernEntityStatus = Azure.Messaging.ServiceBus.Administration.EntityStatus;

namespace ServiceBusExplorer.WindowsAzure
{
    internal class ServiceBusSubscription : ServiceBusEntity, IServiceBusSubscription
    {
        private const string SubscriptionDescriptionCannotBeNull = "The subscription description argument cannot be null.";
        private const string SubscriptionCreated = "The {0} subscription for the {1} topic has been successfully created.";
        private const string SubscriptionDeleted = "The {0} subscription for the {1} topic has been successfully deleted.";
        private const string SubscriptionUpdated = "The {0} subscription for the {1} topic has been successfully updated.";
        private const string TopicDescriptionCannotBeNull = "The topic decsription argument cannot be null.";
        private const string RuleDescriptionCannotBeNull = "The rule description argument cannot be null.";

        private readonly string servicePath = string.Empty;

        public ServiceBusSubscription(ServiceBusNamespace serviceBusNamespace, NamespaceManager namespaceManager) : base(serviceBusNamespace, namespaceManager)
        {
        }

        // Modern SDK constructor for Entra ID authentication
        public ServiceBusSubscription(ServiceBusNamespace serviceBusNamespace, ServiceBusAdministrationClient administrationClient) : base(serviceBusNamespace, administrationClient)
        {
        }

        protected override EntityType EntityType => EntityType.Subscription;

        /// <summary>
        /// Gets a subscription attached to the topic passed a parameter.
        /// </summary>
        /// <param name="topicPath">The name of a topic belonging to the current service namespace base.</param>
        /// <param name="name">The name of the subscription to get.</param>
        /// <returns>Returns the subscription with the specified name.</returns>
        public SubscriptionDescription GetSubscription(string topicPath, string name)
        {
            if (NamespaceManager == null)
            {
                throw new ArgumentException(NamespaceManagerCannotBeNull);
            }
            if (string.IsNullOrWhiteSpace(topicPath))
            {
                throw new ArgumentException(PathCannotBeNull);
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException(NameCannotBeNull);
            }
            if (NamespaceManager != null)
            {
                return RetryHelper.RetryFunc(() => NamespaceManager.GetSubscription(topicPath, name), WriteToLog);
            }
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Retrieves an enumerated collection of subscriptions attached to the topic whose name is passed as a parameter.
        /// </summary>
        /// <param name="topicPath">The name of a topic belonging to the current service namespace base.</param>
        /// <returns>Returns an IEnumerable<SubscriptionDescription/> collection of subscriptions attached to the topic passed as a parameter.</returns>
        public IEnumerable<SubscriptionDescription> GetSubscriptions(string topicPath)
        {
            WriteToLog($"[Subscriptions] GetSubscriptions called for topic '{topicPath}'");
            WriteToLog($"[Subscriptions] AdministrationClient available: {AdministrationClient != null}, NamespaceManager available: {NamespaceManager != null}");
            
            if (string.IsNullOrWhiteSpace(topicPath))
            {
                throw new ArgumentException(PathCannotBeNull);
            }

            // Modern SDK path (Entra ID authentication)
            if (AdministrationClient != null)
            {
                WriteToLog($"[Subscriptions] Using modern SDK path");
                return GetSubscriptionsModernSdk(topicPath, null);
            }

            // Legacy SDK path (connection string authentication)
            if (NamespaceManager != null)
            {
                WriteToLog($"[Subscriptions] Using legacy SDK path");
                return RetryHelper.RetryFunc(() => NamespaceManager.GetSubscriptions(topicPath), WriteToLog);
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Retrieves an enumerated collection of subscriptions attached to the topic passed as a parameter.
        /// </summary>
        /// <param name="topic">A topic belonging to the current service namespace base.</param>
        /// <param name="filter">OData filter.</param>
        /// <returns>Returns an IEnumerable<SubscriptionDescription/> collection of subscriptions attached to the topic passed as a parameter.</returns>
        public IEnumerable<SubscriptionDescription> GetSubscriptions(TopicDescription topic, string filter)
        {
            WriteToLog($"[Subscriptions] GetSubscriptions called for topic '{topic?.Path ?? "<null>"}' with filter '{filter ?? "<null>"}'");
            WriteToLog($"[Subscriptions] AdministrationClient available: {AdministrationClient != null}, NamespaceManager available: {NamespaceManager != null}");
            
            if (topic == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }

            // Modern SDK path (Entra ID authentication)
            if (AdministrationClient != null)
            {
                WriteToLog($"[Subscriptions] Using modern SDK path");
                return GetSubscriptionsModernSdk(topic.Path, filter);
            }

            // Legacy SDK path (connection string authentication)
            if (NamespaceManager != null)
            {
                WriteToLog($"[Subscriptions] Using legacy SDK path");
                return RetryHelper.RetryFunc(() => string.IsNullOrWhiteSpace(filter) ?
                                                   NamespaceManager.GetSubscriptions(topic.Path) :
                                                   NamespaceManager.GetSubscriptions(topic.Path, filter), WriteToLog);
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Gets the uri of a subscription.
        /// </summary>
        /// <param name="topicPath">The name of the topic.</param>
        /// <param name="name">The name of a subscription.</param>
        /// <returns>The absolute uri of the subscription.</returns>
        public Uri GetSubscriptionUri(string topicPath, string name)
        {
            if (IsCloudNamespace())
            {
                return Microsoft.ServiceBus.ServiceBusEnvironment.CreateServiceUri(Scheme, Namespace, string.Concat(servicePath, SubscriptionClient.FormatSubscriptionPath(topicPath, name)));
            }
            else
            {
                var uriBuilder = new UriBuilder
                {
                    Host = NamespaceManager.Address.Host,
                    Path = $"{NamespaceManager.Address.AbsolutePath}/{SubscriptionClient.FormatSubscriptionPath(topicPath, name)}",
                    Scheme = "sb",
                };
                return uriBuilder.Uri;
            }
        }

        /// <summary>
        /// Gets the uri of the deadletter queue for a given subscription.
        /// </summary>
        /// <param name="topicPath">The name of a topic.</param>
        /// <param name="name">The name of a subscription.</param>
        /// <returns>The absolute uri of the deadletter queue.</returns>
        public Uri GetSubscriptionDeadLetterQueueUri(string topicPath, string name)
        {
            if (IsCloudNamespace())
            {
                return Microsoft.ServiceBus.ServiceBusEnvironment.CreateServiceUri(Scheme, Namespace, SubscriptionClient.FormatDeadLetterPath(topicPath, name));
            }
            else
            {
                var uriBuilder = new UriBuilder
                {
                    Host = NamespaceManager.Address.Host,
                    Path = $"{NamespaceManager.Address.AbsolutePath}/{SubscriptionClient.FormatDeadLetterPath(topicPath, name)}",
                    Scheme = "sb",
                };
                return uriBuilder.Uri;
            }
        }

        /// <summary>
        /// Adds a subscription to this topic, with a default pass-through filter added.
        /// </summary>
        /// <param name="topicDescription">A topic belonging to the current service namespace base.</param>
        /// <param name="subscriptionDescription">Metadata of the subscription to be created.</param>
        /// <returns>Returns a newly-created SubscriptionDescription object.</returns>
        public SubscriptionDescription CreateSubscription(TopicDescription topicDescription, SubscriptionDescription subscriptionDescription)
        {
            if (topicDescription == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(DescriptionCannotBeNull);
            }
            
            SubscriptionDescription subscription;
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                subscription = RetryHelper.RetryFunc(() => NamespaceManager.CreateSubscription(subscriptionDescription), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK - simple create first, then update if needed
                var createTask = AdministrationClient.CreateSubscriptionAsync(topicDescription.Path, subscriptionDescription.Name);
                var response = Task.Run(async () => await createTask).Result;
                subscription = ConvertToSubscriptionDescription(response.Value, topicDescription.Path);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, SubscriptionCreated, subscription.Name, topicDescription.Path));
            OnCreated(new ServiceBusHelperEventArgs(new SubscriptionWrapper(subscription, topicDescription), EntityType.Subscription));
            return subscription;
        }
        
        /// <summary>
        /// Converts legacy EntityStatus to modern EntityStatus.
        /// </summary>
        private ModernEntityStatus ConvertLegacyToModernStatus(LegacyEntityStatus legacyStatus)
        {
            switch (legacyStatus)
            {
                case LegacyEntityStatus.Active:
                    return ModernEntityStatus.Active;
                case LegacyEntityStatus.Disabled:
                    return ModernEntityStatus.Disabled;
                case LegacyEntityStatus.SendDisabled:
                    return ModernEntityStatus.SendDisabled;
                case LegacyEntityStatus.ReceiveDisabled:
                    return ModernEntityStatus.ReceiveDisabled;
                default:
                    return ModernEntityStatus.Active;
            }
        }

        /// <summary>
        /// Adds a subscription to this topic, with a default pass-through filter added.
        /// </summary>
        /// <param name="topicDescription">A topic belonging to the current service namespace base.</param>
        /// <param name="subscriptionDescription">Metadata of the subscription to be created.</param>
        /// <param name="ruleDescription">The metadata describing the properties of the rule to be associated with the subscription.</param>
        /// <returns>Returns a newly-created SubscriptionDescription object.</returns>
        public SubscriptionDescription CreateSubscription(TopicDescription topicDescription,
                                                          SubscriptionDescription subscriptionDescription,
                                                          RuleDescription ruleDescription)
        {
            if (topicDescription == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(DescriptionCannotBeNull);
            }
            if (ruleDescription == null)
            {
                throw new ArgumentException(RuleDescriptionCannotBeNull);
            }
            
            SubscriptionDescription subscription;
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                subscription = RetryHelper.RetryFunc(() => NamespaceManager.CreateSubscription(subscriptionDescription, ruleDescription), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK - create subscription first, then add rule
                var createTask = AdministrationClient.CreateSubscriptionAsync(topicDescription.Path, subscriptionDescription.Name);
                var response = Task.Run(async () => await createTask).Result;
                subscription = ConvertToSubscriptionDescription(response.Value, topicDescription.Path);
                
                // Note: For modern SDK, rules are handled separately in ServiceBusRule
                WriteToLog($"[CreateSubscription] Created subscription '{subscription.Name}' with modern SDK. Rule creation will be handled separately.");
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, SubscriptionCreated, subscription.Name, topicDescription.Path));
            OnCreated(new ServiceBusHelperEventArgs(new SubscriptionWrapper(subscription, topicDescription), EntityType.Subscription));
            return subscription;
        }

        /// <summary>
        /// Updates a subscription to this topic.
        /// </summary>
        /// <param name="topicDescription">A topic belonging to the current service namespace base.</param>
        /// <param name="subscriptionDescription">Metadata of the subscription to be updated.</param>
        /// <returns>Returns an updated SubscriptionDescription object.</returns>
        public SubscriptionDescription UpdateSubscription(TopicDescription topicDescription, SubscriptionDescription subscriptionDescription)
        {
            if (topicDescription == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(DescriptionCannotBeNull);
            }
            
            SubscriptionDescription subscription;
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                subscription = RetryHelper.RetryFunc(() => NamespaceManager.UpdateSubscription(subscriptionDescription), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                var updateTask = Task.Run(async () =>
                {
                    var existingResponse = await AdministrationClient.GetSubscriptionAsync(subscriptionDescription.TopicPath, subscriptionDescription.Name);
                    var existingProperties = existingResponse.Value;
                    
                    // Update the properties from the SubscriptionDescription
                    existingProperties.AutoDeleteOnIdle = subscriptionDescription.AutoDeleteOnIdle;
                    existingProperties.DefaultMessageTimeToLive = subscriptionDescription.DefaultMessageTimeToLive;
                    existingProperties.EnableBatchedOperations = subscriptionDescription.EnableBatchedOperations;
                    existingProperties.EnableDeadLetteringOnFilterEvaluationExceptions = subscriptionDescription.EnableDeadLetteringOnFilterEvaluationExceptions;
                    existingProperties.DeadLetteringOnMessageExpiration = subscriptionDescription.EnableDeadLetteringOnMessageExpiration;
                    existingProperties.ForwardDeadLetteredMessagesTo = subscriptionDescription.ForwardDeadLetteredMessagesTo;
                    existingProperties.ForwardTo = subscriptionDescription.ForwardTo;
                    existingProperties.LockDuration = subscriptionDescription.LockDuration;
                    existingProperties.MaxDeliveryCount = subscriptionDescription.MaxDeliveryCount;
                    existingProperties.RequiresSession = subscriptionDescription.RequiresSession;
                    existingProperties.Status = ConvertLegacyToModernStatus(subscriptionDescription.Status);
                    existingProperties.UserMetadata = subscriptionDescription.UserMetadata;
                    
                    var updateResponse = await AdministrationClient.UpdateSubscriptionAsync(existingProperties);
                    return updateResponse.Value;
                });
                
                var updatedProperties = updateTask.Result;
                subscription = ConvertToSubscriptionDescription(updatedProperties, topicDescription.Path);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, SubscriptionUpdated, subscription.Name, topicDescription.Path));
            //OnCreate(new ServiceBusHelperEventArgs(new SubscriptionWrapper(subscription, topicDescription), EntityType.Subscription));
            return subscription;
        }

        /// <summary>
        /// Removes the subscriptions contained in the list passed as a argument.
        /// </summary>
        /// <param name="subscriptionDescriptions">The list containing subscriptions to remove.</param>
        public Task DeleteSubscriptions(IEnumerable<SubscriptionDescription> subscriptionDescriptions)
        {
            if (subscriptionDescriptions == null)
            {
                throw new ArgumentException(SubscriptionDescriptionCannotBeNull);
            }

            return Task.WhenAll(subscriptionDescriptions.Select(DeleteSubscription));
        }

        /// <summary>
        /// Removes the subscription passed as a argument.
        /// </summary>
        /// <param name="subscriptionDescription">The subscription to remove.</param>
        public async Task DeleteSubscription(SubscriptionDescription subscriptionDescription)
        {
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(SubscriptionDescriptionCannotBeNull);
            }
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                await RetryHelper.RetryActionAsync(() => NamespaceManager.DeleteSubscriptionAsync(subscriptionDescription.TopicPath, subscriptionDescription.Name), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                await RetryHelper.RetryActionAsync(() => AdministrationClient.DeleteSubscriptionAsync(subscriptionDescription.TopicPath, subscriptionDescription.Name), WriteToLog);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, SubscriptionDeleted, subscriptionDescription.Name, subscriptionDescription.TopicPath));
            OnDeleted(subscriptionDescription);
        }

        /// <summary>
        /// Modern SDK implementation for retrieving subscriptions using ServiceBusAdministrationClient.
        /// </summary>
        /// <param name="topicPath">The path of the topic.</param>
        /// <param name="filter">Optional filter (not supported in modern SDK).</param>
        /// <returns>Collection of SubscriptionDescription objects.</returns>
        private IEnumerable<SubscriptionDescription> GetSubscriptionsModernSdk(string topicPath, string filter)
        {
            WriteToLog($"[Subscriptions] GetSubscriptionsModernSdk called for topic '{topicPath}' with filter '{filter ?? "<null>"}'");

            if (string.IsNullOrWhiteSpace(topicPath))
            {
                WriteToLog($"[Subscriptions] Topic path is null or empty, returning empty collection");
                return Enumerable.Empty<SubscriptionDescription>();
            }

            try
            {
                WriteToLog($"[Subscriptions] Getting async enumerator from AdministrationClient for subscriptions");
                var asyncEnumerable = AdministrationClient.GetSubscriptionsAsync(topicPath);
                var enumerator = asyncEnumerable.GetAsyncEnumerator();

                WriteToLog($"[Subscriptions] Got async enumerator, creating enumeration task");
                var task = Task.Run(async () =>
                {
                    var subscriptions = new List<SubscriptionDescription>();
                    WriteToLog($"[Subscriptions] Starting async subscription enumeration...");

                    await foreach (var subscriptionProperties in asyncEnumerable)
                    {
                        WriteToLog($"[Subscriptions] Processing subscription: {subscriptionProperties.SubscriptionName}");
                        var subscriptionDescription = ConvertToSubscriptionDescription(subscriptionProperties, topicPath);
                        
                        // Apply filter if specified (simple name-based filtering since modern SDK doesn't support OData filters)
                        if (!string.IsNullOrWhiteSpace(filter))
                        {
                            if (!ApplySubscriptionFilter(subscriptionDescription, filter))
                            {
                                WriteToLog($"[Subscriptions] Subscription '{subscriptionDescription.Name}' filtered out by filter '{filter}'");
                                continue;
                            }
                        }
                        
                        subscriptions.Add(subscriptionDescription);
                        WriteToLog($"[Subscriptions] Added subscription '{subscriptionDescription.Name}' to results. Total message count: {subscriptionDescription.MessageCountDetails?.ActiveMessageCount ?? 0}");
                    }

                    WriteToLog($"[Subscriptions] Async subscription enumeration completed with {subscriptions.Count} subscriptions");
                    return subscriptions;
                });

                WriteToLog($"[Subscriptions] Waiting for task completion with 5s timeout");
                if (task.Wait(TimeSpan.FromSeconds(5)))
                {
                    var result = task.Result;
                    WriteToLog($"[Subscriptions] Task completed successfully, returning {result.Count} subscriptions. Total: {result.Count}");
                    WriteToLog($"[Subscriptions] Returning {result.Count} subscriptions from modern SDK");
                    return result;
                }
                else
                {
                    WriteToLog($"[Subscriptions] Task timed out, returning empty collection");
                    return Enumerable.Empty<SubscriptionDescription>();
                }
            }
            catch (Exception ex)
            {
                WriteToLog($"[Subscriptions] Exception in GetSubscriptionsModernSdk: {ex.GetType().Name}: {ex.Message}");
                WriteToLog($"[Subscriptions] Stack trace: {ex.StackTrace}");
                throw;
            }
        }

        /// <summary>
        /// Converts SubscriptionProperties from modern SDK to legacy SubscriptionDescription.
        /// </summary>
        private SubscriptionDescription ConvertToSubscriptionDescription(SubscriptionProperties subscriptionProperties, string topicPath)
        {
            WriteToLog($"[Subscriptions] Converting SubscriptionProperties '{subscriptionProperties.SubscriptionName}' to SubscriptionDescription");
            
            var subscriptionDescription = new SubscriptionDescription(topicPath, subscriptionProperties.SubscriptionName)
            {
                AutoDeleteOnIdle = subscriptionProperties.AutoDeleteOnIdle,
                DefaultMessageTimeToLive = subscriptionProperties.DefaultMessageTimeToLive,
                EnableBatchedOperations = subscriptionProperties.EnableBatchedOperations,
                EnableDeadLetteringOnFilterEvaluationExceptions = subscriptionProperties.EnableDeadLetteringOnFilterEvaluationExceptions,
                EnableDeadLetteringOnMessageExpiration = subscriptionProperties.DeadLetteringOnMessageExpiration,
                ForwardDeadLetteredMessagesTo = subscriptionProperties.ForwardDeadLetteredMessagesTo,
                ForwardTo = subscriptionProperties.ForwardTo,
                LockDuration = subscriptionProperties.LockDuration,
                MaxDeliveryCount = subscriptionProperties.MaxDeliveryCount,
                RequiresSession = subscriptionProperties.RequiresSession,
                Status = ConvertEntityStatus(subscriptionProperties.Status),
                UserMetadata = subscriptionProperties.UserMetadata
            };

            // CRITICAL: Get runtime information for message counts
            WriteToLog($"[Subscriptions] Getting runtime properties for subscription '{subscriptionProperties.SubscriptionName}'");
            try
            {
                var runtimeTask = Task.Run(async () =>
                {
                    var runtimeProps = await AdministrationClient.GetSubscriptionRuntimePropertiesAsync(topicPath, subscriptionProperties.SubscriptionName);
                    return runtimeProps.Value;
                });

                if (runtimeTask.Wait(TimeSpan.FromSeconds(3)))
                {
                    var runtimeProperties = runtimeTask.Result;
                    WriteToLog($"[Subscriptions] Got runtime properties: ActiveMessages={runtimeProperties.ActiveMessageCount}, DeadLetters={runtimeProperties.DeadLetterMessageCount}");
                    
                    // Store runtime message counts in a global dictionary for UI access
                    // Since MessageCountDetails is read-only, we'll bypass it entirely
                    var subscriptionKey = $"{topicPath}/{subscriptionProperties.SubscriptionName}";
                    
                    // Store in the public MessageCountCache that the UI can access
                    MessageCountCache.StoreRuntimeMessageCounts(subscriptionKey, runtimeProperties.ActiveMessageCount, runtimeProperties.DeadLetterMessageCount);
                    
                    WriteToLog($"[Subscriptions] Stored runtime message counts for key: {subscriptionKey}");
                }
                else
                {
                    WriteToLog($"[Subscriptions] Runtime properties request timed out for subscription '{subscriptionProperties.SubscriptionName}'");
                }
            }
            catch (Exception ex)
            {
                WriteToLog($"[Subscriptions] Failed to get runtime properties for subscription '{subscriptionProperties.SubscriptionName}': {ex.Message}");
            }

            WriteToLog($"[Subscriptions] Converted to SubscriptionDescription: {subscriptionDescription.Name}");
            return subscriptionDescription;
        }
        
        /// <summary>
        /// Static dictionary to store runtime message counts for subscriptions.
        /// </summary>
        private static Dictionary<string, (long active, long deadLetter)> _runtimeMessageCounts = 
            new Dictionary<string, (long, long)>();
        
        /// <summary>
        /// Store runtime message counts for a subscription.
        /// </summary>
        private static void StoreRuntimeMessageCounts(string subscriptionKey, long activeMessages, long deadLetterMessages)
        {
            _runtimeMessageCounts[subscriptionKey] = (activeMessages, deadLetterMessages);
        }
        
        /// <summary>
        /// Get runtime message counts for a subscription.
        /// </summary>
        public static (long active, long deadLetter) GetRuntimeMessageCounts(string subscriptionKey)
        {
            return _runtimeMessageCounts.TryGetValue(subscriptionKey, out var counts) ? counts : (0, 0);
        }
        
        /// <summary>
        /// Get all available runtime message count keys.
        /// </summary>
        public static IEnumerable<string> GetAllRuntimeKeys()
        {
            return _runtimeMessageCounts.Keys;
        }

        /// <summary>
        /// Converts modern SDK EntityStatus to legacy EntityStatus.
        /// </summary>
        private LegacyEntityStatus ConvertEntityStatus(ModernEntityStatus modernStatus)
        {
            if (modernStatus == ModernEntityStatus.Active)
                return LegacyEntityStatus.Active;
            if (modernStatus == ModernEntityStatus.Disabled)
                return LegacyEntityStatus.Disabled;
            if (modernStatus == ModernEntityStatus.ReceiveDisabled)
                return LegacyEntityStatus.ReceiveDisabled;
            if (modernStatus == ModernEntityStatus.SendDisabled)
                return LegacyEntityStatus.SendDisabled;
            
            return LegacyEntityStatus.Active; // Default fallback
        }

        /// <summary>
        /// Simple filter implementation for subscriptions (name-based filtering).
        /// </summary>
        private bool ApplySubscriptionFilter(SubscriptionDescription subscription, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return true;

            // Simple name-based filtering since modern SDK doesn't support full OData filters
            return subscription.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
