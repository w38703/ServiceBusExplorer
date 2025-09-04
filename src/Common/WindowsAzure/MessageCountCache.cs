using System.Collections.Generic;
using System.Linq;

namespace ServiceBusExplorer.WindowsAzure
{
    /// <summary>
    /// Public cache for runtime message counts to work around MessageCountDetails read-only properties.
    /// </summary>
    public static class MessageCountCache
    {
        /// <summary>
        /// Static dictionary to store runtime message counts for subscriptions.
        /// </summary>
        private static Dictionary<string, (long active, long deadLetter)> _runtimeMessageCounts = 
            new Dictionary<string, (long, long)>();
        
        /// <summary>
        /// Store runtime message counts for a subscription.
        /// </summary>
        public static void StoreRuntimeMessageCounts(string subscriptionKey, long activeMessages, long deadLetterMessages)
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
    }
}
