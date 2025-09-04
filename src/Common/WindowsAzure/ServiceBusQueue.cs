using Microsoft.ServiceBus.Messaging;
using ServiceBusExplorer.Enums;
using ServiceBusExplorer.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus.Administration;
using System.Diagnostics;

namespace ServiceBusExplorer.WindowsAzure
{
    internal class ServiceBusQueue : ServiceBusEntity, IServiceBusQueue
    {
        private const string QueueDescriptionCannotBeNull = "The queue description argument cannot be null.";
        private const string QueueCreated = "The queue {0} has been successfully created.";
        private const string QueueDeleted = "The queue {0} has been successfully deleted.";
        private const string QueueRenamed = "The queue {0} has been successfully renamed to {1}.";
        private const string QueueUpdated = "The queue {0} has been successfully updated.";
     
        private readonly string servicePath = string.Empty;      

        public ServiceBusQueue(ServiceBusNamespace serviceBusNamespace, Microsoft.ServiceBus.NamespaceManager namespaceManager)
            : base(serviceBusNamespace, namespaceManager)
        {
        }

        public ServiceBusQueue(ServiceBusNamespace serviceBusNamespace, ServiceBusAdministrationClient administrationClient)
            : base(serviceBusNamespace, administrationClient)
        {
        }

        protected override EntityType EntityType => EntityType.Queue;

        /// <summary>
        /// Retrieves an enumerable collection of all queues in the service bus namespace.
        /// </summary>
        /// <param name="filter">OData filter.</param>
        /// <returns>Returns an IEnumerable<QueueDescription/> collection of all queues in the service namespace, or
        /// an empty collection if no queue exists in this service namespace.</returns>
        public IEnumerable<QueueDescription> GetQueues(string filter, int timeoutInSeconds)
        {
            var overallSw = Stopwatch.StartNew();
            WriteToLog($"[Queues] Begin GetQueues filter='{filter ?? "<null>"}' timeout={timeoutInSeconds}s Mode={(AdministrationClient!=null?"Modern":"Legacy")} EntityPath='{ServiceBusNamespace.EntityPath}'");
            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                if (string.IsNullOrEmpty(ServiceBusNamespace.EntityPath))
                {
                    var queues = new List<QueueDescription>();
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
                        var filterSw = Stopwatch.StartNew();
                        WriteToLog($"[Queues] Processing filter segment '{splitFilter}'");
                        try
                        {
                            // Modern SDK uses async enumerator
                            var asyncQueues = AdministrationClient.GetQueuesAsync();
                            var task = Task.Run(async () =>
                            {
                                var result = new List<QueueDescription>();
                                await foreach (var queueProperties in asyncQueues)
                                {
                                    // Convert QueueProperties to QueueDescription for backward compatibility
                                    var queueDesc = ConvertToQueueDescription(queueProperties);
                                    
                                    // Apply filter if specified
                                    if (string.IsNullOrWhiteSpace(splitFilter) || 
                                        ApplyFilter(queueDesc, splitFilter))
                                    {
                                        result.Add(queueDesc);
                                    }
                                }
                                return result;
                            });

                            // Wait with timeout
                            if (task.Wait(TimeSpan.FromSeconds(timeoutInSeconds)))
                            {
                                queues.AddRange(task.Result);
                WriteToLog($"[Queues] Filter segment '{splitFilter}' returned {task.Result.Count} queues in {filterSw.ElapsedMilliseconds} ms (accumulated {queues.Count})");
                            }
                            else
                            {
                                throw new TimeoutException();
                            }
                        }
            catch (Exception ex) when (!(ex is TimeoutException))
                        {
                WriteToLog($"[Queues] Error getting queues with filter '{splitFilter}': {ex.Message}. Stack: {ex.StackTrace}");
                        }
                    }
            overallSw.Stop();
            WriteToLog($"[Queues] Completed enumeration. Total={queues.Count} Elapsed={overallSw.ElapsedMilliseconds} ms");
                    return queues;
                }

                return new List<QueueDescription> {
                    GetQueueUsingEntityPath(timeoutInSeconds)
                };
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                if (string.IsNullOrEmpty(ServiceBusNamespace.EntityPath))
                {
            WriteToLog($"[Queues][Legacy] Start enumeration filter='{filter}' timeout={timeoutInSeconds}s");
                    var taskList = new List<Task>();
                    //Documentation states AND is the only logical clause allowed in the filter (And FYI a maximum of only 3 filter expressions allowed)
                    //https://docs.microsoft.com/en-us/dotnet/api/microsoft.servicebus.namespacemanager.getqueuesasync?view=azure-dotnet#Microsoft_ServiceBus_NamespaceManager_GetQueuesAsync_System_String_
                    //Split on ' OR ' and combine queues returned
                    IEnumerable<QueueDescription> queues = new List<QueueDescription>();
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
                        var filterSw = Stopwatch.StartNew();
                        var task = string.IsNullOrWhiteSpace(filter) ? NamespaceManager.GetQueuesAsync() : NamespaceManager.GetQueuesAsync(splitFilter);
                        taskList.Add(task);
                        taskList.Add(Task.Delay(TimeSpan.FromSeconds(timeoutInSeconds)));
                        Task.WaitAny(taskList.ToArray());
                        if (task.IsCompleted)
                        {
                            queues = queues.Union(task.Result);
                            taskList.Clear();
                            WriteToLog($"[Queues][Legacy] Segment '{splitFilter}' returned {task.Result.Count()} queues in {filterSw.ElapsedMilliseconds} ms (accumulated {queues.Count()})");
                        }
                        else
                        {
                            throw new TimeoutException();
                        }
                    }
                    WriteToLog($"[Queues][Legacy] Completed enumeration total={queues.Count()} elapsed={overallSw.ElapsedMilliseconds} ms");
                    return queues;
                }

                return new List<QueueDescription> {
                    GetQueueUsingEntityPath(timeoutInSeconds)
                };
            }
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Retrieves the queue from the service namespace.
        /// </summary>
        /// <param name="path">Path of the queue relative to the service namespace base address.</param>
        /// <returns>A QueueDescription handle to the queue, or null if the queue does not exist in the service namespace. </returns>
        public QueueDescription GetQueue(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }
            if (NamespaceManager != null)
            {
                return RetryHelper.RetryFunc(() => NamespaceManager.GetQueue(path), WriteToLog);
            }
            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Gets the uri of a queue.
        /// </summary>
        /// <param name="queuePath">The name of a queue.</param>
        /// <returns>The absolute uri of the queue.</returns>
        public Uri GetQueueUri(string queuePath)
        {
            if (IsCloudNamespace())
            {
                return Microsoft.ServiceBus.ServiceBusEnvironment.CreateServiceUri(Scheme, Namespace, string.Concat(servicePath, queuePath));
            }
            else
            {
                var uriBuilder = new UriBuilder
                {
                    Host = NamespaceManager.Address.Host,
                    Path = $"{NamespaceManager.Address.AbsolutePath}/{queuePath}",
                    Scheme = "sb",
                };
                return uriBuilder.Uri;
            }
        }

        /// <summary>
        /// Gets the uri of the deadletter queue for a given queue.
        /// </summary>
        /// <param name="queuePath">The name of a queue.</param>
        /// <returns>the absolute uri of the deadletter queue.</returns>
        public Uri GetQueueDeadLetterQueueUri(string queuePath)
        {
            if (IsCloudNamespace())
            {
                return Microsoft.ServiceBus.ServiceBusEnvironment.CreateServiceUri(Scheme, Namespace, string.Concat(servicePath, QueueClient.FormatDeadLetterPath(queuePath)));
            }
            else
            {
                var uriBuilder = new UriBuilder
                {
                    Host = NamespaceManager.Address.Host,
                    Path = $"{NamespaceManager.Address.AbsolutePath}/{QueueClient.FormatDeadLetterPath(queuePath)}",
                    Scheme = "sb",
                };
                return uriBuilder.Uri;
            }
        }

        /// <summary>
        /// Creates a new queue in the service namespace with the given name.
        /// </summary>
        /// <param name="description">A QueueDescription object describing the attributes with which the new queue will be created.</param>
        /// <returns>Returns a newly-created QueueDescription object.</returns>
        public QueueDescription CreateQueue(QueueDescription description)
        {
            if (description == null)
            {
                throw new ArgumentException(DescriptionCannotBeNull);
            }

            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                try
                {
                    var createQueueOptions = ConvertToCreateQueueOptions(description);
                    var task = Task.Run(async () => await AdministrationClient.CreateQueueAsync(createQueueOptions));
                    var response = task.GetAwaiter().GetResult();
                    
                    var queue = ConvertToQueueDescription(response.Value);
                    Log(string.Format(CultureInfo.CurrentCulture, QueueCreated, description.Path));
                    OnCreated(queue);
                    return queue;
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error creating queue with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                var queue = RetryHelper.RetryFunc(() => NamespaceManager.CreateQueue(description), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, QueueCreated, description.Path));
                OnCreated(queue);
                return queue;
            }

            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Updates a queue in the service namespace with the given name.
        /// </summary>
        /// <param name="description">A QueueDescription object describing the attributes with which the new queue will be updated.</param>
        /// <returns>Returns an updated QueueDescription object.</returns>
        public QueueDescription UpdateQueue(QueueDescription description)
        {
            if (description == null)
            {
                throw new ArgumentException(DescriptionCannotBeNull);
            }

            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                try
                {
                    // First get the existing queue properties
                    var getTask = Task.Run(async () => await AdministrationClient.GetQueueAsync(description.Path));
                    var existingQueue = getTask.GetAwaiter().GetResult();
                    
                    // Update only the mutable properties
                    UpdateQueueProperties(existingQueue.Value, description);
                    
                    // Save the updated properties
                    var updateTask = Task.Run(async () => await AdministrationClient.UpdateQueueAsync(existingQueue.Value));
                    var response = updateTask.GetAwaiter().GetResult();
                    
                    var queue = ConvertToQueueDescription(response.Value);
                    Log(string.Format(CultureInfo.CurrentCulture, QueueUpdated, description.Path));
                    OnCreated(queue);
                    return queue;
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error updating queue with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                var queue = RetryHelper.RetryFunc(() => NamespaceManager.UpdateQueue(description), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, QueueUpdated, description.Path));
                OnCreated(queue);
                return queue;
            }

            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        /// <summary>
        /// Deletes all the queues in the list.
        /// <param name="queues">A list of queues to delete.</param>
        /// </summary>
        public async Task DeleteQueues(IEnumerable<string> queues)
        {
            if (queues == null)
            {
                return;
            }

            await Task.WhenAll(queues.Select(DeleteQueue));
        }

        /// <summary>
        /// Deletes the queue passed as a argument.
        /// </summary>
        /// <param name="queueDescription">The queue to delete.</param>
        public async Task DeleteQueue(QueueDescription queueDescription)
        {
            if (queueDescription == null)
            {
                throw new ArgumentException(QueueDescriptionCannotBeNull);
            }

            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                try
                {
                    await AdministrationClient.DeleteQueueAsync(queueDescription.Path);
                    Log(string.Format(CultureInfo.CurrentCulture, QueueDeleted, queueDescription.Path));
                    OnDeleted(queueDescription);
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error deleting queue with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                await RetryHelper.RetryActionAsync(() => NamespaceManager.DeleteQueueAsync(queueDescription.Path), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, QueueDeleted, queueDescription.Path));
                OnDeleted(queueDescription);
            }
            else
            {
                throw new ApplicationException(ServiceBusIsDisconnected);
            }
        }

        /// <summary>
        /// Renames a queue inside a namespace.
        /// </summary>
        /// <param name="path">The path to an existing queue.</param>
        /// <param name="newPath">The new path to the renamed queue.</param>
        /// <returns>Returns a QueueDescription with the new name.</returns>
        public QueueDescription RenameQueue(string path, string newPath)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }
            if (string.IsNullOrWhiteSpace(newPath))
            {
                throw new ArgumentException(NewPathCannotBeNull);
            }

            if (AdministrationClient != null)
            {
                // Modern SDK doesn't have RenameQueue, so we need to get->create->delete
                try
                {
                    // Get the existing queue
                    var getTask = Task.Run(async () => await AdministrationClient.GetQueueAsync(path));
                    var existingQueue = getTask.GetAwaiter().GetResult();
                    
                    // Create options for the new queue with the same configuration
                    var createOptions = ConvertToCreateQueueOptions(ConvertToQueueDescription(existingQueue.Value));
                    createOptions = new CreateQueueOptions(newPath)
                    {
                        MaxSizeInMegabytes = createOptions.MaxSizeInMegabytes,
                        RequiresDuplicateDetection = createOptions.RequiresDuplicateDetection,
                        RequiresSession = createOptions.RequiresSession,
                        DefaultMessageTimeToLive = createOptions.DefaultMessageTimeToLive,
                        LockDuration = createOptions.LockDuration,
                        DuplicateDetectionHistoryTimeWindow = createOptions.DuplicateDetectionHistoryTimeWindow,
                        MaxDeliveryCount = createOptions.MaxDeliveryCount,
                        EnableBatchedOperations = createOptions.EnableBatchedOperations,
                        Status = createOptions.Status,
                        ForwardTo = createOptions.ForwardTo,
                        ForwardDeadLetteredMessagesTo = createOptions.ForwardDeadLetteredMessagesTo,
                        EnablePartitioning = createOptions.EnablePartitioning,
                        AutoDeleteOnIdle = createOptions.AutoDeleteOnIdle
                    };

                    // Create the new queue
                    var createTask = Task.Run(async () => await AdministrationClient.CreateQueueAsync(createOptions));
                    var newQueue = createTask.GetAwaiter().GetResult();

                    // Delete the old queue
                    var deleteTask = Task.Run(async () => await AdministrationClient.DeleteQueueAsync(path));
                    deleteTask.GetAwaiter().GetResult();

                    var queueDescription = ConvertToQueueDescription(newQueue.Value);
                    Log(string.Format(CultureInfo.CurrentCulture, QueueRenamed, path, newPath));
                    OnDeleted(new QueueDescription(path));
                    OnCreated(queueDescription);
                    return queueDescription;
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error renaming queue with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                var queueDescription = RetryHelper.RetryFunc(() => NamespaceManager.RenameQueue(path, newPath), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, QueueRenamed, path, newPath));
                OnDeleted(new QueueDescription(path));
                OnCreated(queueDescription);
                return queueDescription;
            }

            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        private QueueDescription GetQueueUsingEntityPath(int timeoutInSeconds)
        {
            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                try
                {
                    var task = Task.Run(async () => await AdministrationClient.GetQueueAsync(ServiceBusNamespace.EntityPath));
                    if (task.Wait(TimeSpan.FromSeconds(timeoutInSeconds)))
                    {
                        return ConvertToQueueDescription(task.Result.Value);
                    }
                    else
                    {
                        throw new TimeoutException();
                    }
                }
                catch (Exception ex) when (!(ex is TimeoutException))
                {
                    WriteToLog($"Error getting queue using entity path with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                var taskList = new List<Task>();
                var getQueueTask = NamespaceManager.GetQueueAsync(ServiceBusNamespace.EntityPath);
                taskList.Add(getQueueTask);
                taskList.Add(Task.Delay(TimeSpan.FromSeconds(timeoutInSeconds)));
                Task.WaitAny(taskList.ToArray());
                if (getQueueTask.IsCompleted)
                {
                    try
                    {
                        return getQueueTask.Result;
                    }
                    catch (AggregateException ex)
                    {
                        throw ex.InnerExceptions.First();
                    }
                }
                throw new TimeoutException();
            }

            throw new ApplicationException(ServiceBusIsDisconnected);
        }

        private async Task DeleteQueue(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(PathCannotBeNull);
            }

            if (AdministrationClient != null)
            {
                // Use modern ServiceBusAdministrationClient (works for both SAS and Entra ID)
                try
                {
                    await AdministrationClient.DeleteQueueAsync(path);
                    Log(string.Format(CultureInfo.CurrentCulture, QueueDeleted, path));
                    OnDeleted(new QueueDescription(path));
                }
                catch (Exception ex)
                {
                    WriteToLog($"Error deleting queue with modern SDK: {ex.Message}");
                    throw;
                }
            }
            else if (NamespaceManager != null)
            {
                // Legacy implementation
                await RetryHelper.RetryActionAsync(() => NamespaceManager.DeleteQueueAsync(path), WriteToLog);
                Log(string.Format(CultureInfo.CurrentCulture, QueueDeleted, path));
                OnDeleted(new QueueDescription(path));
            }
            else
            {
                throw new ApplicationException(ServiceBusIsDisconnected);
            }
        }

        #region Helper Methods for Modern SDK

        /// <summary>
        /// Updates QueueProperties (modern SDK) with values from QueueDescription (legacy).
        /// Only updates mutable properties.
        /// </summary>
        private void UpdateQueueProperties(QueueProperties properties, QueueDescription description)
        {
            properties.MaxSizeInMegabytes = description.MaxSizeInMegabytes;
            properties.DefaultMessageTimeToLive = description.DefaultMessageTimeToLive;
            properties.LockDuration = description.LockDuration;
            properties.DuplicateDetectionHistoryTimeWindow = description.DuplicateDetectionHistoryTimeWindow;
            properties.MaxDeliveryCount = description.MaxDeliveryCount;
            properties.EnableBatchedOperations = description.EnableBatchedOperations;
            properties.Status = ConvertToModernEntityStatus(description.Status);
            properties.ForwardTo = description.ForwardTo;
            properties.ForwardDeadLetteredMessagesTo = description.ForwardDeadLetteredMessagesTo;
            properties.AutoDeleteOnIdle = description.AutoDeleteOnIdle;
        }

        /// <summary>
        /// Converts QueueDescription (legacy) to CreateQueueOptions (modern SDK) for creating queues.
        /// </summary>
        private CreateQueueOptions ConvertToCreateQueueOptions(QueueDescription queueDescription)
        {
            var options = new CreateQueueOptions(queueDescription.Path)
            {
                MaxSizeInMegabytes = queueDescription.MaxSizeInMegabytes,
                RequiresDuplicateDetection = queueDescription.RequiresDuplicateDetection,
                RequiresSession = queueDescription.RequiresSession,
                DefaultMessageTimeToLive = queueDescription.DefaultMessageTimeToLive,
                LockDuration = queueDescription.LockDuration,
                DuplicateDetectionHistoryTimeWindow = queueDescription.DuplicateDetectionHistoryTimeWindow,
                MaxDeliveryCount = queueDescription.MaxDeliveryCount,
                EnableBatchedOperations = queueDescription.EnableBatchedOperations,
                Status = ConvertToModernEntityStatus(queueDescription.Status),
                ForwardTo = queueDescription.ForwardTo,
                ForwardDeadLetteredMessagesTo = queueDescription.ForwardDeadLetteredMessagesTo,
                EnablePartitioning = queueDescription.EnablePartitioning,
                AutoDeleteOnIdle = queueDescription.AutoDeleteOnIdle
            };

            return options;
        }

        /// <summary>
        /// Converts EntityStatus (legacy) to EntityStatus (modern SDK).
        /// </summary>
        private Azure.Messaging.ServiceBus.Administration.EntityStatus ConvertToModernEntityStatus(Microsoft.ServiceBus.Messaging.EntityStatus status)
        {
            var statusString = status.ToString();
            switch (statusString)
            {
                case "Active":
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Active;
                case "Disabled":
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Disabled;
                case "SendDisabled":
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.SendDisabled;
                case "ReceiveDisabled":
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.ReceiveDisabled;
                default:
                    return Azure.Messaging.ServiceBus.Administration.EntityStatus.Active;
            }
        }

        /// <summary>
        /// Converts a QueueProperties (modern SDK) to QueueDescription (legacy) for backward compatibility.
        /// </summary>
        private QueueDescription ConvertToQueueDescription(QueueProperties queueProperties)
        {
            var queueDescription = new QueueDescription(queueProperties.Name)
            {
                MaxSizeInMegabytes = queueProperties.MaxSizeInMegabytes,
                RequiresDuplicateDetection = queueProperties.RequiresDuplicateDetection,
                RequiresSession = queueProperties.RequiresSession,
                DefaultMessageTimeToLive = queueProperties.DefaultMessageTimeToLive,
                LockDuration = queueProperties.LockDuration,
                DuplicateDetectionHistoryTimeWindow = queueProperties.DuplicateDetectionHistoryTimeWindow,
                MaxDeliveryCount = queueProperties.MaxDeliveryCount,
                EnableBatchedOperations = queueProperties.EnableBatchedOperations,
                Status = ConvertEntityStatus(queueProperties.Status),
                ForwardTo = queueProperties.ForwardTo,
                ForwardDeadLetteredMessagesTo = queueProperties.ForwardDeadLetteredMessagesTo,
                EnablePartitioning = queueProperties.EnablePartitioning,
                AutoDeleteOnIdle = queueProperties.AutoDeleteOnIdle
            };

            return queueDescription;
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
        /// Applies OData-style filter to queue description for filtering (simplified version for modern SDK).
        /// </summary>
        private bool ApplyFilter(QueueDescription queue, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return true;

            var lowerFilter = filter.ToLowerInvariant();
            var queueName = queue.Path.ToLowerInvariant();

            // Simple name-based filtering (can be enhanced for more complex OData filters)
            if (lowerFilter.Contains("startswith"))
            {
                var startIndex = lowerFilter.IndexOf("'") + 1;
                var endIndex = lowerFilter.LastIndexOf("'");
                if (startIndex > 0 && endIndex > startIndex)
                {
                    var prefix = lowerFilter.Substring(startIndex, endIndex - startIndex);
                    return queueName.StartsWith(prefix);
                }
            }
            else if (lowerFilter.Contains("contains"))
            {
                var startIndex = lowerFilter.IndexOf("'") + 1;
                var endIndex = lowerFilter.LastIndexOf("'");
                if (startIndex > 0 && endIndex > startIndex)
                {
                    var substring = lowerFilter.Substring(startIndex, endIndex - startIndex);
                    return queueName.Contains(substring);
                }
            }

            // Default: treat as name contains filter
            return queueName.Contains(lowerFilter.Replace("'", ""));
        }

        #endregion
    }
}
