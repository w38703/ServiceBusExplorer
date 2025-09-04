using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ServiceBus.Messaging;
using ServiceBusExplorer.Enums;
using ServiceBusExplorer.Helpers;
using Azure.Messaging.ServiceBus.Administration;

namespace ServiceBusExplorer.WindowsAzure
{
    internal class ServiceBusTopic : ServiceBusEntity, IServiceBusTopic
    {
        private const string TopicDescriptionCannotBeNull = "The topic decsription argument cannot be null.";
        private const string TopicCreated = "The topic {0} has been successfully created.";
        private const string TopicDeleted = "The topic {0} has been successfully deleted.";
        private const string TopicRenamed = "The topic {0} has been successfully renamed to {1}.";
        private const string TopicUpdated = "The topic {0} has been successfully updated.";

        private readonly string servicePath = string.Empty;

        public ServiceBusTopic(ServiceBusNamespace serviceBusNamespace, Microsoft.ServiceBus.NamespaceManager namespaceManager)
            : base(serviceBusNamespace, namespaceManager)
        {
        }

        public ServiceBusTopic(ServiceBusNamespace serviceBusNamespace, ServiceBusAdministrationClient administrationClient)
            : base(serviceBusNamespace, administrationClient)
        {
        }

        protected override EntityType EntityType => EntityType.Topic;

        /// <summary>
        /// Retrieves the topic from the service namespace.
        /// </summary>
        /// <param name="path">Path of the topic relative to the service namespace base address.</param>
        /// <returns>A TopicDescription handle to the topic, or null if the topic does not exist in the service namespace.</returns>
        public TopicDescription GetTopic(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }

            if (NamespaceManager != null)
            {
                return RetryHelper.RetryFunc(() => NamespaceManager.GetTopic(path), WriteToLog);
            }
            
            if (AdministrationClient != null)
            {
                var topicProperties = RetryHelper.RetryFunc(() => AdministrationClient.GetTopicAsync(path).GetAwaiter().GetResult(), WriteToLog);
                return ConvertToTopicDescription(topicProperties.Value);
            }

            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Retrieves an enumerable collection of all topics in the service bus namespace.
        /// </summary>
        /// <param name="filter">OData filter.</param>
        /// <returns>Returns an IEnumerable<TopicDescription/> collection of all topics in the service namespace.
        ///          Returns an empty collection if no topic exists in this service namespace.</returns>
        public IEnumerable<TopicDescription> GetTopics(string filter, int timeoutInSeconds)
        {
            WriteToLog($"[Topics] GetTopics called - AdministrationClient available: {AdministrationClient != null}, NamespaceManager available: {NamespaceManager != null}");
            
            if (AdministrationClient != null)
            {
                WriteToLog($"[Topics] Using modern SDK path");
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                if (string.IsNullOrEmpty(ServiceBusNamespace.EntityPath))
                {
                    WriteToLog($"[Topics] No entity path - enumerating all topics");
                    var topics = new List<TopicDescription>();
                    var filters = new List<string>();
                    if (string.IsNullOrWhiteSpace(filter))
                    {
                        filters.Add(filter);
                    }
                    else
                    {
                        filters = filter.ToLowerInvariant().Split(new[] { " or " }, StringSplitOptions.None).ToList();
                    }

                    foreach (var splitFilter in filters)
                    {
                        WriteToLog($"[Topics] Processing filter: '{splitFilter}'");
                        try
                        {
                            // Modern SDK uses async enumerator
                            WriteToLog($"[Topics] Getting async enumerator from AdministrationClient");
                            var asyncTopics = AdministrationClient.GetTopicsAsync();
                            WriteToLog($"[Topics] Got async enumerator, creating enumeration task");
                            var task = Task.Run(async () =>
                            {
                                var result = new List<TopicDescription>();
                                WriteToLog($"[Topics] Starting async enumeration...");
                                await foreach (var topicProperties in asyncTopics)
                                {
                                    WriteToLog($"[Topics] Processing topic: {topicProperties?.Name ?? "<null>"}");
                                    // Convert TopicProperties to TopicDescription for backward compatibility
                                    var topicDesc = ConvertToTopicDescription(topicProperties);
                                    WriteToLog($"[Topics] Converted to TopicDescription: {topicDesc?.Path ?? "<null>"}");
                                    
                                    // Apply filter if specified
                                    if (string.IsNullOrWhiteSpace(splitFilter) || 
                                        ApplyFilter(topicDesc, splitFilter))
                                    {
                                        result.Add(topicDesc);
                                        WriteToLog($"[Topics] Added topic '{topicDesc.Path}' to results");
                                    }
                                    else
                                    {
                                        WriteToLog($"[Topics] Topic '{topicDesc.Path}' filtered out");
                                    }
                                }
                                WriteToLog($"[Topics] Async enumeration completed with {result.Count} topics");
                                return result;
                            });

                            WriteToLog($"[Topics] Waiting for task completion with {timeoutInSeconds}s timeout");
                            // Wait with timeout
                            if (task.Wait(TimeSpan.FromSeconds(timeoutInSeconds)))
                            {
                                topics.AddRange(task.Result);
                                WriteToLog($"[Topics] Task completed successfully, added {task.Result.Count} topics. Total: {topics.Count}");
                            }
                            else
                            {
                                WriteToLog($"[Topics] Task timed out after {timeoutInSeconds} seconds");
                                throw new TimeoutException();
                            }
                        }
                        catch (Exception ex) when (!(ex is TimeoutException))
                        {
                            WriteToLog($"[Topics] Error getting topics with filter '{splitFilter}': {ex.Message}. Stack: {ex.StackTrace}");
                        }
                    }
                    WriteToLog($"[Topics] Returning {topics.Count} topics from modern SDK");
                    return topics;
                }

                WriteToLog($"[Topics] Entity path specified - using single topic lookup");
                return new List<TopicDescription> {
                    GetTopicUsingEntityPath(timeoutInSeconds)
                };
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                //Documentation states AND is the only logical clause allowed in the filter
                //https://docs.microsoft.com/en-us/dotnet/api/microsoft.servicebus.namespacemanager.gettopicsasync?view=azure-dotnet
                //Split on ' OR ' and combine queues returned
                var taskList = new List<Task>();
                if (string.IsNullOrEmpty(ServiceBusNamespace.EntityPath))
                {
                    IEnumerable<TopicDescription> topics = new List<TopicDescription>();
                    var filters = new List<string>();
                    if (string.IsNullOrWhiteSpace(filter))
                    {
                        filters.Add(filter);
                    }
                    else
                    {
                        filters = filter.ToLowerInvariant().Split(new[] { " or " }, StringSplitOptions.None).ToList();
                    }

                    foreach (var splitFilter in filters)
                    {
                        var task = string.IsNullOrWhiteSpace(filter) ? NamespaceManager.GetTopicsAsync() : NamespaceManager.GetTopicsAsync(splitFilter);
                        taskList.Add(task);
                        taskList.Add(Task.Delay(TimeSpan.FromSeconds(timeoutInSeconds)));
                        Task.WaitAny(taskList.ToArray());
                        if (task.IsCompleted)
                        {
                            topics = topics.Union(task.Result);
                            taskList.Clear();
                        }
                        else
                        {
                            throw new TimeoutException();
                        }
                    }
                    return topics;
                }

                return new List<TopicDescription> {
                    GetTopicUsingEntityPath(timeoutInSeconds)
                };
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Gets the uri of a topic.
        /// </summary>
        /// <param name="topicPath">The name of a topic.</param>
        /// <returns>The absolute uri of the topic.</returns>
        public Uri GetTopicUri(string topicPath)
        {
            if (IsCloudNamespace())
            {
                return Microsoft.ServiceBus.ServiceBusEnvironment.CreateServiceUri(Scheme, Namespace, string.Concat(servicePath, topicPath));
            }
            else
            {
                var uriBuilder = new UriBuilder
                {
                    Host = NamespaceManager.Address.Host,
                    Path = $"{NamespaceManager.Address.AbsolutePath}/{topicPath}",
                    Scheme = "sb",
                };
                return uriBuilder.Uri;
            }
        }

        /// <summary>
        /// Creates a new topic in the service namespace with the given name.
        /// </summary>
        /// <param name="topicDescription">A TopicDescription object describing the attributes with which the new topic will be created.</param>
        /// <returns>Returns a newly-created TopicDescription object.</returns>
        public TopicDescription CreateTopic(TopicDescription topicDescription)
        {
            if (topicDescription == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            
            TopicDescription topic;
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                topic = RetryHelper.RetryFunc(() => NamespaceManager.CreateTopic(topicDescription), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                var createTask = AdministrationClient.CreateTopicAsync(topicDescription.Path);
                var response = Task.Run(async () => await createTask).Result;
                topic = ConvertToTopicDescription(response.Value);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, TopicCreated, topicDescription.Path));
            OnCreated(topic);
            return topic;
        }

        /// <summary>
        /// Updates a topic in the service namespace with the given name.
        /// </summary>
        /// <param name="topicDescription">A TopicDescription object describing the attributes with which the new topic will be updated.</param>
        /// <returns>Returns an updated TopicDescription object.</returns>
        public TopicDescription UpdateTopic(TopicDescription topicDescription)
        {
            if (topicDescription == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            
            TopicDescription topic;
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                topic = RetryHelper.RetryFunc(() => NamespaceManager.UpdateTopic(topicDescription), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                var updateTask = Task.Run(async () =>
                {
                    var existingResponse = await AdministrationClient.GetTopicAsync(topicDescription.Path);
                    var existingProperties = existingResponse.Value;
                    
                    // Update the properties from the TopicDescription
                    existingProperties.AutoDeleteOnIdle = topicDescription.AutoDeleteOnIdle;
                    existingProperties.DefaultMessageTimeToLive = topicDescription.DefaultMessageTimeToLive;
                    existingProperties.EnableBatchedOperations = topicDescription.EnableBatchedOperations;
                    existingProperties.EnablePartitioning = topicDescription.EnablePartitioning;
                    existingProperties.MaxSizeInMegabytes = topicDescription.MaxSizeInMegabytes;
                    existingProperties.RequiresDuplicateDetection = topicDescription.RequiresDuplicateDetection;
                    if (topicDescription.RequiresDuplicateDetection)
                    {
                        existingProperties.DuplicateDetectionHistoryTimeWindow = topicDescription.DuplicateDetectionHistoryTimeWindow;
                    }
                    existingProperties.Status = ConvertLegacyToModernStatus(topicDescription.Status);
                    existingProperties.UserMetadata = topicDescription.UserMetadata;
                    
                    var updateResponse = await AdministrationClient.UpdateTopicAsync(existingProperties);
                    return updateResponse.Value;
                });
                
                var updatedProperties = updateTask.Result;
                topic = ConvertToTopicDescription(updatedProperties);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, TopicUpdated, topicDescription.Path));
            OnCreated(topic);
            return topic;
        }
        
        /// <summary>
        /// Converts legacy EntityStatus to modern EntityStatus.
        /// </summary>
        private Azure.Messaging.ServiceBus.Administration.EntityStatus ConvertLegacyToModernStatus(Microsoft.ServiceBus.Messaging.EntityStatus legacyStatus)
        {
            switch (legacyStatus)
            {
                case Microsoft.ServiceBus.Messaging.EntityStatus.Active:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Active;
                case Microsoft.ServiceBus.Messaging.EntityStatus.Disabled:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Disabled;
                case Microsoft.ServiceBus.Messaging.EntityStatus.SendDisabled:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.SendDisabled;
                case Microsoft.ServiceBus.Messaging.EntityStatus.ReceiveDisabled:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.ReceiveDisabled;
                default:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Active;
            }
        }

        /// <summary>
        /// Deletes all the topics in the list.
        /// <param name="topics">A list of topics to delete.</param>
        /// </summary>
        public async Task DeleteTopics(IEnumerable<string> topics)
        {
            if (topics == null)
            {
                return;
            }

            await Task.WhenAll(topics.Select(DeleteTopic));
        }

        /// <summary>
        /// Deletes the topic passed as a argument.
        /// </summary>
        /// <param name="topic">The topic to delete.</param>
        public async Task DeleteTopic(TopicDescription topic)
        {
            if (topic == null)
            {
                throw new ArgumentException(TopicDescriptionCannotBeNull);
            }
            
            if (NamespaceManager != null)
            {
                // Use legacy NamespaceManager
                await RetryHelper.RetryActionAsync(() => NamespaceManager.DeleteTopicAsync(topic.Path), WriteToLog);
            }
            else if (AdministrationClient != null)
            {
                // Use modern SDK
                await RetryHelper.RetryActionAsync(() => AdministrationClient.DeleteTopicAsync(topic.Path), WriteToLog);
            }
            else
            {
                throw new InvalidOperationException("Neither NamespaceManager nor AdministrationClient is available");
            }
            
            Log(string.Format(CultureInfo.CurrentCulture, TopicDeleted, topic.Path));
            OnDeleted(topic);
        }

        /// <summary>
        /// Renames a topic inside a namespace.
        /// </summary>
        /// <param name="path">The path to an existing topic.</param>
        /// <param name="newPath">The new path to the renamed topic.</param>
        /// <returns>Returns a TopicDescription with the new name.</returns>
        public TopicDescription RenameTopic(string path, string newPath)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }
            if (string.IsNullOrWhiteSpace(newPath))
            {
                throw new ArgumentException(NewPathCannotBeNull);
            }
            
            if (NamespaceManager != null)
            {
                var topicDescription = RetryHelper.RetryFunc(() => NamespaceManager.RenameTopic(path, newPath), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, TopicRenamed, path, newPath));
                OnDeleted(new TopicDescription(path));
                OnCreated(topicDescription);
                return topicDescription;
            }
            
            if (AdministrationClient != null)
            {
                // Modern SDK doesn't support direct rename operation
                // We need to get the original topic, create a new one with the new name, and delete the old one
                try
                {
                    var originalTopic = RetryHelper.RetryFunc(() => AdministrationClient.GetTopicAsync(path).GetAwaiter().GetResult(), WriteToLog);
                    var topicProperties = originalTopic.Value;
                    
                    // Create new topic options with the same properties but new name
                    var createTopicOptions = new Azure.Messaging.ServiceBus.Administration.CreateTopicOptions(newPath)
                    {
                        AutoDeleteOnIdle = topicProperties.AutoDeleteOnIdle,
                        DefaultMessageTimeToLive = topicProperties.DefaultMessageTimeToLive,
                        DuplicateDetectionHistoryTimeWindow = topicProperties.DuplicateDetectionHistoryTimeWindow,
                        EnableBatchedOperations = topicProperties.EnableBatchedOperations,
                        EnablePartitioning = topicProperties.EnablePartitioning,
                        MaxSizeInMegabytes = topicProperties.MaxSizeInMegabytes,
                        RequiresDuplicateDetection = topicProperties.RequiresDuplicateDetection,
                        Status = topicProperties.Status,
                        UserMetadata = topicProperties.UserMetadata
                    };
                    
                    var newTopic = RetryHelper.RetryFunc(() => AdministrationClient.CreateTopicAsync(createTopicOptions).GetAwaiter().GetResult(), WriteToLog);
                    
                    // Delete the original topic
                    RetryHelper.RetryAction(() => AdministrationClient.DeleteTopicAsync(path).GetAwaiter().GetResult(), WriteToLog);
                    
                    var newTopicDescription = ConvertToTopicDescription(newTopic.Value);
                    Log(string.Format(CultureInfo.CurrentCulture, TopicRenamed, path, newPath));
                    OnDeleted(new TopicDescription(path));
                    OnCreated(newTopicDescription);
                    return newTopicDescription;
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error renaming topic from '{path}' to '{newPath}': {ex.Message}");
                    throw;
                }
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        private TopicDescription GetTopicUsingEntityPath(int timeoutInSeconds)
        {
            if (NamespaceManager != null)
            {
                var taskList = new List<Task>();
                var getTopicTask = NamespaceManager.GetTopicAsync(ServiceBusNamespace.EntityPath);
                taskList.Add(getTopicTask);
                taskList.Add(Task.Delay(TimeSpan.FromSeconds(timeoutInSeconds)));
                Task.WaitAny(taskList.ToArray());
                if (getTopicTask.IsCompleted)
                {
                    try
                    {
                        return getTopicTask.Result;
                    }
                    catch (AggregateException ex)
                    {
                        throw ex.InnerExceptions.First();
                    }
                }
                throw new TimeoutException();
            }
            
            if (AdministrationClient != null)
            {
                var task = Task.Run(async () =>
                {
                    var topicProperties = await AdministrationClient.GetTopicAsync(ServiceBusNamespace.EntityPath);
                    return ConvertToTopicDescription(topicProperties.Value);
                });
                
                if (task.Wait(TimeSpan.FromSeconds(timeoutInSeconds)))
                {
                    return task.Result;
                }
                throw new TimeoutException();
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        private async Task DeleteTopic(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }
            
            if (NamespaceManager != null)
            {
                await RetryHelper.RetryActionAsync(() => NamespaceManager.DeleteTopicAsync(path), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, TopicDeleted, path));
                OnDeleted(new TopicDescription(path));
                return;
            }
            
            if (AdministrationClient != null)
            {
                await RetryHelper.RetryActionAsync(() => AdministrationClient.DeleteTopicAsync(path), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, TopicDeleted, path));
                OnDeleted(new TopicDescription(path));
                return;
            }
            
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        #region Helper Methods for Modern SDK

        /// <summary>
        /// Converts a TopicProperties (modern SDK) to TopicDescription (legacy) for backward compatibility.
        /// </summary>
        private TopicDescription ConvertToTopicDescription(Azure.Messaging.ServiceBus.Administration.TopicProperties topicProperties)
        {
            var topicDescription = new TopicDescription(topicProperties.Name)
            {
                MaxSizeInMegabytes = topicProperties.MaxSizeInMegabytes,
                RequiresDuplicateDetection = topicProperties.RequiresDuplicateDetection,
                DefaultMessageTimeToLive = topicProperties.DefaultMessageTimeToLive,
                DuplicateDetectionHistoryTimeWindow = topicProperties.DuplicateDetectionHistoryTimeWindow,
                EnableBatchedOperations = topicProperties.EnableBatchedOperations,
                Status = ConvertEntityStatus(topicProperties.Status),
                EnablePartitioning = topicProperties.EnablePartitioning,
                AutoDeleteOnIdle = topicProperties.AutoDeleteOnIdle,
                SupportOrdering = topicProperties.SupportOrdering
            };

            return topicDescription;
        }

        /// <summary>
        /// Converts EntityStatus (modern SDK) to EntityStatus (legacy) for backward compatibility.
        /// </summary>
        private Microsoft.ServiceBus.Messaging.EntityStatus ConvertEntityStatus(Azure.Messaging.ServiceBus.Administration.EntityStatus status)
        {
            var statusString = status.ToString();
            switch (statusString)
            {
                case "Active":
                    return Microsoft.ServiceBus.Messaging.EntityStatus.Active;
                case "Disabled":
                    return Microsoft.ServiceBus.Messaging.EntityStatus.Disabled;
                case "SendDisabled":
                    return Microsoft.ServiceBus.Messaging.EntityStatus.SendDisabled;
                case "ReceiveDisabled":
                    return Microsoft.ServiceBus.Messaging.EntityStatus.ReceiveDisabled;
                default:
                    return Microsoft.ServiceBus.Messaging.EntityStatus.Active;
            }
        }

        /// <summary>
        /// Applies OData-style filter to topic description for filtering (simplified version for modern SDK).
        /// </summary>
        private bool ApplyFilter(TopicDescription topic, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return true;

            var lowerFilter = filter.ToLowerInvariant();
            var topicName = topic.Path.ToLowerInvariant();

            // Simple name-based filtering (can be enhanced for more complex OData filters)
            if (lowerFilter.Contains("startswith"))
            {
                var startIndex = lowerFilter.IndexOf("'") + 1;
                var endIndex = lowerFilter.LastIndexOf("'");
                if (startIndex > 0 && endIndex > startIndex)
                {
                    var prefix = lowerFilter.Substring(startIndex, endIndex - startIndex);
                    return topicName.StartsWith(prefix);
                }
            }
            else if (lowerFilter.Contains("contains"))
            {
                var startIndex = lowerFilter.IndexOf("'") + 1;
                var endIndex = lowerFilter.LastIndexOf("'");
                if (startIndex > 0 && endIndex > startIndex)
                {
                    var substring = lowerFilter.Substring(startIndex, endIndex - startIndex);
                    return topicName.Contains(substring);
                }
            }

            // Default: treat as name contains filter
            return topicName.Contains(lowerFilter.Replace("'", ""));
        }

        #endregion
    }
}
