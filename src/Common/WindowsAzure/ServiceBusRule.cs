using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ServiceBus;
using Microsoft.ServiceBus.Messaging;
using ServiceBusExplorer.Enums;
using ServiceBusExplorer.Helpers;
using Azure.Messaging.ServiceBus.Administration;

namespace ServiceBusExplorer.WindowsAzure
{
    internal class ServiceBusRule : ServiceBusEntity, IServiceBusRule
    {
        private const string SubscriptionDescriptionCannotBeNull = "The subscription description argument cannot be null.";
        private const string RuleDescriptionCannotBeNull = "The rule description argument cannot be null.";
        private const string RuleCannotBeNull = "The rule argument cannot be null.";
        private const string RuleCreated = "The {0} rule for the {1} subscription has been successfully created.";
        private const string RuleDeleted = "The {0} rule for the {1} subscription has been successfully deleted.";

        private MessagingFactory messagingFactory;

        public ServiceBusRule(ServiceBusNamespace serviceBusNamespace, NamespaceManager namespaceManager)
            : base(serviceBusNamespace, namespaceManager)
        {
        }

        // Modern SDK constructor for Entra ID authentication
        public ServiceBusRule(ServiceBusNamespace serviceBusNamespace, ServiceBusAdministrationClient administrationClient)
            : base(serviceBusNamespace, administrationClient)
        {
        }

        protected override EntityType EntityType => EntityType.Rule;

        /// <summary>
        /// Retrieves an enumerated collection of rules attached to the subscription passed as a parameter.
        /// </summary>
        /// <param name="subscription">A subscription belonging to the current service namespace base.</param>
        /// <returns>Returns an IEnumerable<SubscriptionDescription/> collection of rules attached to the subscription passed as a parameter.</returns>
        public IEnumerable<RuleDescription> GetRules(SubscriptionDescription subscription)
        {
            WriteToLog($"[Rules] GetRules called for subscription '{subscription?.Name ?? "<null>"}' in topic '{subscription?.TopicPath ?? "<null>"}'");
            WriteToLog($"[Rules] AdministrationClient available: {AdministrationClient != null}, NamespaceManager available: {NamespaceManager != null}");
            
            if (subscription == null)
            {
                throw new ArgumentException(SubscriptionDescriptionCannotBeNull);
            }

            // Modern SDK path (Entra ID authentication)
            if (AdministrationClient != null)
            {
                WriteToLog($"[Rules] Using modern SDK path");
                return GetRulesModernSdk(subscription.TopicPath, subscription.Name);
            }

            // Legacy SDK path (connection string authentication)  
            if (NamespaceManager != null)
            {
                WriteToLog($"[Rules] Using legacy SDK path");
                return RetryHelper.RetryFunc(() => NamespaceManager.GetRules(subscription.TopicPath, subscription.Name), WriteToLog);
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Retrieves an enumerated collection of rules attached to the subscription passed as a parameter.
        /// </summary>
        /// <param name="topicPath">The name of a topic belonging to the current service namespace base.</param>
        /// <param name="name">The name of a subscription belonging to the topic passed as a parameter.</param>
        /// <returns>Returns an IEnumerable<SubscriptionDescription/> collection of rules attached to the subscription passed as a parameter.</returns>
        public IEnumerable<RuleDescription> GetRules(string topicPath, string name)
        {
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
                return RetryHelper.RetryFunc(() => NamespaceManager.GetRules(topicPath, name), WriteToLog);
            }
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Adds a rule to this subscription, with a default pass-through filter added.
        /// </summary>
        /// <param name="subscriptionDescription">The subscription to add the rule to.</param>
        /// <param name="ruleDescription">Metadata of the rule to be created.</param>
        /// <returns>Returns a newly-created RuleDescription object.</returns>
        public RuleDescription AddRule(SubscriptionDescription subscriptionDescription, RuleDescription ruleDescription)
        {
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(SubscriptionDescriptionCannotBeNull);
            }
            if (ruleDescription == null)
            {
                throw new ArgumentException(RuleDescriptionCannotBeNull);
            }
            
            RuleDescription rule;
            
            if (NamespaceManager != null)
            {
                // Use legacy approach with SubscriptionClient
                var subscriptionClient = GetMessagingFactory().CreateSubscriptionClient(subscriptionDescription.TopicPath,
                                                                                   subscriptionDescription.Name);
                RetryHelper.RetryAction(() => subscriptionClient.AddRule(ruleDescription), WriteToLog);
                var func = (() => NamespaceManager.GetRules(subscriptionDescription.TopicPath, subscriptionDescription.Name));
                var rules = RetryHelper.RetryFunc(func, WriteToLog);
                rule = rules.FirstOrDefault(r => r.Name == ruleDescription.Name);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                var createRuleOptions = ConvertToCreateRuleOptions(ruleDescription);
                var createTask = AdministrationClient.CreateRuleAsync(subscriptionDescription.TopicPath, subscriptionDescription.Name, createRuleOptions);
                var response = Task.Run(async () => await createTask).Result;
                rule = ConvertToRuleDescription(response.Value);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, RuleCreated, ruleDescription.Name, subscriptionDescription.Name));
            OnCreated(new ServiceBusHelperEventArgs(new RuleWrapper(rule, subscriptionDescription), EntityType));
            return rule;
        }
        
        /// <summary>
        /// Converts RuleDescription from legacy SDK to modern CreateRuleOptions.
        /// </summary>
        private CreateRuleOptions ConvertToCreateRuleOptions(RuleDescription ruleDescription)
        {
            var createRuleOptions = new CreateRuleOptions(ruleDescription.Name);
            
            // Convert filter
            if (ruleDescription.Filter != null)
            {
                createRuleOptions.Filter = ConvertToModernRuleFilter(ruleDescription.Filter);
            }
            
            // Convert action  
            if (ruleDescription.Action != null && ruleDescription.Action.GetType().Name != "EmptyRuleAction")
            {
                createRuleOptions.Action = ConvertToModernRuleAction(ruleDescription.Action);
            }
            
            return createRuleOptions;
        }
        
        /// <summary>
        /// Converts legacy RuleFilter to modern RuleFilter.
        /// </summary>
        private Azure.Messaging.ServiceBus.Administration.RuleFilter ConvertToModernRuleFilter(Microsoft.ServiceBus.Messaging.Filter legacyFilter)
        {
            switch (legacyFilter)
            {
                case Microsoft.ServiceBus.Messaging.SqlFilter sqlFilter:
                    return new SqlRuleFilter(sqlFilter.SqlExpression);
                case Microsoft.ServiceBus.Messaging.CorrelationFilter correlationFilter:
                    var modernCorrelationFilter = new CorrelationRuleFilter();
                    modernCorrelationFilter.CorrelationId = correlationFilter.CorrelationId;
                    modernCorrelationFilter.MessageId = correlationFilter.MessageId;
                    modernCorrelationFilter.To = correlationFilter.To;
                    modernCorrelationFilter.ReplyTo = correlationFilter.ReplyTo;
                    modernCorrelationFilter.Subject = correlationFilter.Label; // Label -> Subject in modern SDK
                    modernCorrelationFilter.SessionId = correlationFilter.SessionId;
                    modernCorrelationFilter.ReplyToSessionId = correlationFilter.ReplyToSessionId;
                    modernCorrelationFilter.ContentType = correlationFilter.ContentType;
                    
                    if (correlationFilter.Properties != null)
                    {
                        foreach (var prop in correlationFilter.Properties)
                        {
                            modernCorrelationFilter.ApplicationProperties[prop.Key] = prop.Value;
                        }
                    }
                    
                    return modernCorrelationFilter;
                default:
                    // Handle TrueFilter, FalseFilter and other unknown filters
                    // Check the actual type name since they might be handled differently
                    var filterTypeName = legacyFilter.GetType().Name;
                    if (filterTypeName.Contains("True"))
                        return new TrueRuleFilter();
                    else if (filterTypeName.Contains("False"))
                        return new FalseRuleFilter();
                    else
                        return new TrueRuleFilter(); // Default fallback
            }
        }
        
        /// <summary>
        /// Converts legacy RuleAction to modern RuleAction.
        /// </summary>
        private Azure.Messaging.ServiceBus.Administration.RuleAction ConvertToModernRuleAction(Microsoft.ServiceBus.Messaging.RuleAction legacyAction)
        {
            switch (legacyAction)
            {
                case Microsoft.ServiceBus.Messaging.SqlRuleAction sqlAction:
                    return new Azure.Messaging.ServiceBus.Administration.SqlRuleAction(sqlAction.SqlExpression);
                default:
                    return null; // No action
            }
        }

        /// <summary>
        /// Removes the rules contained in the list passed as a argument.
        /// </summary>
        /// <param name="wrappers">The list containing the ruleWrappers of the rules to remove.</param>
        public void RemoveRules(IEnumerable<RuleWrapper> wrappers)
        {
            if (wrappers == null)
            {
                throw new ArgumentException(RuleDescriptionCannotBeNull);
            }
            foreach (var wrapper in wrappers)
            {
                RemoveRule(wrapper.SubscriptionDescription, wrapper.RuleDescription);
            }
        }

        /// <summary>
        /// Removes the rule passed as a argument.
        /// </summary>
        /// <param name="subscriptionDescription">A subscription belonging to the current service namespace base.</param>
        /// <param name="rule">The rule to remove.</param>
        public void RemoveRule(SubscriptionDescription subscriptionDescription, RuleDescription rule)
        {
            if (subscriptionDescription == null)
            {
                throw new ArgumentException(SubscriptionDescriptionCannotBeNull);
            }
            if (rule == null)
            {
                throw new ArgumentException(RuleCannotBeNull);
            }
            
            if (NamespaceManager != null)
            {
                // Use legacy approach with SubscriptionClient
                var subscriptionClient = GetMessagingFactory().CreateSubscriptionClient(subscriptionDescription.TopicPath,
                                                                                   subscriptionDescription.Name);
                RetryHelper.RetryAction(() => subscriptionClient.RemoveRule(rule.Name), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, RuleDeleted, rule.Name, subscriptionClient.Name));
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                var deleteTask = AdministrationClient.DeleteRuleAsync(subscriptionDescription.TopicPath, subscriptionDescription.Name, rule.Name);
                Task.Run(async () => await deleteTask).Wait();
                Log(string.Format(CultureInfo.CurrentCulture, RuleDeleted, rule.Name, subscriptionDescription.Name));
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            OnDeleted(new ServiceBusHelperEventArgs(new RuleWrapper(rule, subscriptionDescription), EntityType.Rule));
        }

        private MessagingFactory GetMessagingFactory()
        {
            if (messagingFactory == null || messagingFactory.IsClosed)
            {
                var builder = new ServiceBusConnectionStringBuilder(ServiceBusNamespace.ConnectionString)
                {
                    EntityPath = string.Empty
                };
                messagingFactory = MessagingFactory.CreateFromConnectionString(builder.ToString());
            }

            return messagingFactory;
        }

        /// <summary>
        /// Modern SDK implementation for retrieving rules using ServiceBusAdministrationClient.
        /// </summary>
        /// <param name="topicPath">The path of the topic.</param>
        /// <param name="subscriptionName">The name of the subscription.</param>
        /// <returns>Collection of RuleDescription objects.</returns>
        private IEnumerable<RuleDescription> GetRulesModernSdk(string topicPath, string subscriptionName)
        {
            WriteToLog($"[Rules] GetRulesModernSdk called for subscription '{subscriptionName}' in topic '{topicPath}'");

            if (string.IsNullOrWhiteSpace(topicPath) || string.IsNullOrWhiteSpace(subscriptionName))
            {
                WriteToLog($"[Rules] Topic path or subscription name is null/empty, returning empty collection");
                return Enumerable.Empty<RuleDescription>();
            }

            try
            {
                WriteToLog($"[Rules] Getting async enumerator from AdministrationClient for rules");
                var asyncEnumerable = AdministrationClient.GetRulesAsync(topicPath, subscriptionName);
                var enumerator = asyncEnumerable.GetAsyncEnumerator();

                WriteToLog($"[Rules] Got async enumerator, creating enumeration task");
                var task = Task.Run(async () =>
                {
                    var rules = new List<RuleDescription>();
                    WriteToLog($"[Rules] Starting async rule enumeration...");

                    await foreach (var ruleProperties in asyncEnumerable)
                    {
                        WriteToLog($"[Rules] Processing rule: {ruleProperties.Name}");
                        try
                        {
                            var ruleDescription = ConvertToRuleDescription(ruleProperties);
                            rules.Add(ruleDescription);
                            WriteToLog($"[Rules] Added rule '{ruleDescription.Name}' to results (Filter: {ruleDescription.Filter?.GetType()?.Name ?? "None"}, Action: {ruleDescription.Action?.GetType()?.Name ?? "None"})");
                        }
                        catch (Exception ex)
                        {
                            WriteToLog($"[Rules] Failed to convert rule '{ruleProperties.Name}': {ex.Message}");
                        }
                    }

                    WriteToLog($"[Rules] Async rule enumeration completed with {rules.Count} rules");
                    return rules;
                });

                WriteToLog($"[Rules] Waiting for task completion with 3s timeout");
                if (task.Wait(TimeSpan.FromSeconds(3)))
                {
                    var result = task.Result;
                    WriteToLog($"[Rules] Task completed successfully, returning {result.Count} rules");
                    return result;
                }
                else
                {
                    WriteToLog($"[Rules] Task timed out, returning empty collection");
                    return Enumerable.Empty<RuleDescription>();
                }
            }
            catch (Exception ex)
            {
                WriteToLog($"[Rules] Exception in GetRulesModernSdk: {ex.GetType().Name}: {ex.Message}");
                WriteToLog($"[Rules] Stack trace: {ex.StackTrace}");
                throw;
            }
        }

        /// <summary>
        /// Converts RuleProperties from modern SDK to legacy RuleDescription.
        /// </summary>
        private RuleDescription ConvertToRuleDescription(RuleProperties ruleProperties)
        {
            WriteToLog($"[Rules] Converting RuleProperties '{ruleProperties.Name}' to RuleDescription");
            WriteToLog($"[Rules] Rule filter type: {ruleProperties.Filter?.GetType()?.Name ?? "None"}");
            WriteToLog($"[Rules] Rule action type: {ruleProperties.Action?.GetType()?.Name ?? "None"}");
            
            var ruleDescription = new RuleDescription(ruleProperties.Name)
            {
                Filter = ConvertFilter(ruleProperties.Filter),
                Action = ConvertAction(ruleProperties.Action)
            };

            WriteToLog($"[Rules] Converted to RuleDescription: {ruleDescription.Name} (Filter: {ruleDescription.Filter?.GetType()?.Name ?? "None"}, Action: {ruleDescription.Action?.GetType()?.Name ?? "None"})");
            return ruleDescription;
        }

        /// <summary>
        /// Converts modern SDK Filter to legacy Filter.
        /// </summary>
        private Microsoft.ServiceBus.Messaging.Filter ConvertFilter(Azure.Messaging.ServiceBus.Administration.RuleFilter modernFilter)
        {
            WriteToLog($"[Rules] Converting filter of type: {modernFilter?.GetType()?.Name ?? "None"}");
            
            if (modernFilter is SqlRuleFilter sqlFilter)
            {
                WriteToLog($"[Rules] Converting SqlRuleFilter with expression: '{sqlFilter.SqlExpression ?? "<null>"}'");
                return new SqlFilter(sqlFilter.SqlExpression);
            }
            if (modernFilter is CorrelationRuleFilter correlationFilter)
            {
                WriteToLog($"[Rules] Converting CorrelationRuleFilter with CorrelationId: '{correlationFilter.CorrelationId ?? "<null>"}'");
                return new CorrelationFilter
                {
                    CorrelationId = correlationFilter.CorrelationId,
                    MessageId = correlationFilter.MessageId,
                    To = correlationFilter.To,
                    ReplyTo = correlationFilter.ReplyTo,
                    Label = correlationFilter.Subject,
                    SessionId = correlationFilter.SessionId,
                    ReplyToSessionId = correlationFilter.ReplyToSessionId,
                    ContentType = correlationFilter.ContentType
                };
            }
            
            WriteToLog($"[Rules] Unknown filter type, defaulting to TrueFilter");
            // Default to TrueFilter if unknown type
            return new SqlFilter("1=1");
        }

        /// <summary>
        /// Converts modern SDK Action to legacy Action.
        /// </summary>
        private Microsoft.ServiceBus.Messaging.RuleAction ConvertAction(Azure.Messaging.ServiceBus.Administration.RuleAction modernAction)
        {
            WriteToLog($"[Rules] Converting action of type: {modernAction?.GetType()?.Name ?? "None"}");
            
            if (modernAction is Azure.Messaging.ServiceBus.Administration.SqlRuleAction sqlAction)
            {
                WriteToLog($"[Rules] Converting SqlRuleAction with expression: '{sqlAction.SqlExpression ?? "<null>"}'");
                return new Microsoft.ServiceBus.Messaging.SqlRuleAction(sqlAction.SqlExpression);
            }
            
            WriteToLog($"[Rules] No action or unknown action type, returning null");
            return null; // No action
        }
    }
}
