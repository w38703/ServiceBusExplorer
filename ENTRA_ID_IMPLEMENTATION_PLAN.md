# Service Bus Explorer - Entra ID Authentication Implementation Plan

## Overview
This document outlines the implementation plan for adding Entra ID (Azure AD) authentication support to the Service Bus Explorer using `InteractiveBrowserCredential` with Azure resource discovery capabilities.

## Goals
- [ ] Add Entra ID authentication alongside existing SAS authentication
- [ ] Enable discovery of Service Bus namespaces based on user's Azure permissions
- [ ] Modernize to use latest Azure Service Bus SDK
- [ ] Maintain backward compatibility with existing SAS connections
- [ ] Provide seamless user experience for authentication method selection

---

## Phase 1: Project Dependencies Update

### 1.1 Update NuGet Packages
- [x] **ServiceBusExplorer.csproj**: Replace `WindowsAzure.ServiceBus` with modern packages
- [x] **Common.csproj**: Add Azure Identity and Resource Manager packages
- [x] **ServiceBusExplorer.Tests.csproj**: Update test project dependencies

**Required Packages:**
```xml
<PackageReference Include="Azure.Messaging.ServiceBus" Version="7.18.1" />
<PackageReference Include="Azure.Identity" Version="1.12.0" />
<PackageReference Include="Azure.ResourceManager" Version="1.12.0" />
<PackageReference Include="Azure.ResourceManager.ServiceBus" Version="1.1.0" />
```

**Files to Modify:**
- `src/ServiceBusExplorer/ServiceBusExplorer.csproj`
- `src/Common/Common.csproj`
- `src/ServiceBusExplorer.Tests/ServiceBusExplorer.Tests.csproj`

---

## Phase 2: Core Authentication Infrastructure

### 2.1 Create Azure Identity Helper
- [x] Create `src/Common/Helpers/AzureIdentityHelper.cs`
- [x] Implement `CreateInteractiveBrowserCredential()` method
- [x] Implement `DiscoverServiceBusNamespacesAsync()` method
- [x] Implement `ValidateAccessAsync()` method
- [x] Add error handling and logging

### 2.2 Create Service Bus Namespace Info Model
- [x] Create `ServiceBusNamespaceInfo` class in AzureIdentityHelper.cs
- [x] Add properties: Name, ResourceGroup, SubscriptionId, Location, Endpoint, Sku
- [x] Add methods for resource ARM ID generation

### 2.3 Update ServiceBusNamespace Class
- [x] Add `ServiceBusNamespaceAuthenticationType` enum
- [x] Add new properties for Entra ID auth
  - [x] `AuthenticationType` property
  - [x] `TenantId` property  
  - [x] `TokenCredential` property
  - [x] `SubscriptionId` property
  - [x] `ResourceGroupName` property
- [x] Add new constructor for Entra ID authentication
- [x] Update existing constructors to set default auth type
- [x] Add connection string format for Entra ID storage

**Files to Modify:**
- `src/Common/Helpers/ServiceBusNamespace.cs`

---

## Phase 3: Service Bus Helper Modernization

### 3.1 Update ServiceBusHelper Class
- [x] Replace `MessagingFactory` field with `ServiceBusClient`
- [x] Add `ServiceBusAdministrationClient` field
- [x] Update `CreateMessagingFactory()` to `CreateServiceBusClient()`
- [x] Add `CreateAdministrationClient()` method
- [x] Update all factory usage to use new clients
- [x] Add proper disposal methods for new clients

### 3.2 Update Connection Logic
- [x] Modify `Connect()` method to handle both auth types
- [x] Update connection validation for Entra ID
- [x] Add token refresh handling
- [x] Update connection string parsing logic

**Files to Modify:**
- `src/Common/Helpers/ServiceBusHelper.cs`

---

## Phase 4: User Interface Updates ✅ COMPLETE

### 4.1 Update ConnectForm Design ✅ COMPLETE
- [x] Add authentication method selection radio buttons
  - [x] "Shared Access Key (SAS)" radio button (`rbSasAuthentication`)
  - [x] "Microsoft Entra ID" radio button (`rbEntraIdAuthentication`)
- [x] Add Entra ID authentication controls
  - [x] Tenant ID textbox (optional) (`txtTenantId`, `lblTenantId`)
  - [x] "Discover Namespaces" button (`btnDiscoverNamespaces`)
  - [x] Discovered namespaces dropdown (`cboDiscoveredNamespaces`, `lblDiscoveredNamespaces`)
  - [x] Progress bar for discovery operations (`progressBarDiscovery`)

### 4.2 Update ConnectForm Logic ✅ COMPLETE
- [x] Add radio button event handlers (`rbSasAuthentication_CheckedChanged`, `rbEntraIdAuthentication_CheckedChanged`)
- [x] Implement namespace discovery click handler (`btnDiscoverNamespaces_Click`)
- [x] Add async discovery method with progress indication (`DiscoverNamespacesAsync`)
- [x] Add namespace selection change handler (`cboDiscoveredNamespaces_SelectedIndexChanged`)
- [x] Update validation logic for both auth types
- [x] Add authentication method switching logic with control visibility management
- [x] Add error handling and user feedback

**Files Modified:**
- ✅ `src/ServiceBusExplorer/Forms/ConnectForm.cs` - Logic and event handlers implemented
- ✅ `src/ServiceBusExplorer/Forms/ConnectForm.Designer.cs` - UI controls added and configured

**Implementation Status:** Complete ✅ - All UI controls added, event handlers implemented, form builds successfully

---

## Phase 5: Configuration and Storage ✅ COMPLETE

### 5.1 Update Configuration Storage ✅ COMPLETE
- [x] Extend connection string parsing for Entra ID format
- [x] Add `GetServiceBusNamespaceUsingEntraId()` method
- [x] Update `SaveConnectionString()` for Entra ID format
- [x] Add secure token credential storage approach (credentials not persisted)

### 5.2 Update Configuration Format ✅ COMPLETE
- [x] Define Entra ID connection string format: `EntraId=true;TenantId={tid};Endpoint={endpoint};SubscriptionId={sid};ResourceGroup={rg};TransportType={tt}`
- [x] Add backward compatibility checks
- [x] Update configuration file schema support
- [x] Add helper methods for Entra ID configuration management

**Files Modified:**
- ✅ `src/Common/Helpers/ServiceBusNamespace.cs` - Extended connection string parsing and configuration
- ✅ `src/ServiceBusExplorer/Forms/ConnectForm.cs` - Updated connection string building for Entra ID

**Implementation Status:** Complete ✅ - Entra ID connection strings can be saved, loaded, and parsed correctly

**Key Features Added:**
- **Connection String Format**: New Entra ID-specific format with tenant, subscription, and resource group information
- **Parsing Logic**: `GetServiceBusNamespaceUsingEntraId()` method to parse Entra ID connection strings
- **Helper Methods**: `CreateEntraIdServiceBusNamespace()` and `SaveEntraIdConnection()` for easier configuration
- **UI Integration**: Updated `BuildCurrentConnectionString()` to generate appropriate connection strings based on authentication method
- **Backward Compatibility**: Existing SAS connections continue to work unchanged

---

## Phase 6: SDK Migration and Compatibility

### 6.1 Update Entity Management Operations ✅ COMPLETE
- [x] Replace `NamespaceManager` usage with `ServiceBusAdministrationClient` for ServiceBusQueue
- [x] Update ServiceBusQueue operations (create, delete, get, update, rename)
- [x] Add backward compatibility with legacy NamespaceManager
- [x] Update ServiceBusHelper to create queue entities with modern or legacy clients
- [x] Add helper methods for converting between modern and legacy SDK types

### 6.2 Update Topic and Subscription Operations 🔄 IN PROGRESS
- [x] Replace `NamespaceManager` with `ServiceBusAdministrationClient` for ServiceBusTopic
- [x] Replace `NamespaceManager` with `ServiceBusAdministrationClient` for ServiceBusSubscription  
- [x] Replace `NamespaceManager` with `ServiceBusAdministrationClient` for ServiceBusRule
- [x] Update Topic operations (create, delete, get, update, enumerate)
- [x] Update Subscription operations (create, delete, get, update, enumerate)
- [x] Update Rule operations (create, delete, get, enumerate)
- [x] Add dual-constructor pattern for modern/legacy SDK support
- [x] Add conversion helpers (TopicProperties -> TopicDescription, SubscriptionProperties -> SubscriptionDescription, RuleProperties -> RuleDescription)
- [x] **Add comprehensive logging throughout Phase 6.2 implementation** ✅ COMPLETE
  - [x] ServiceBusSubscription logging with message count details
  - [x] ServiceBusRule logging with filter/action conversion details  
  - [x] ServiceBusHelper entity initialization logging
  - [x] MainForm Rules processing logging
- [x] **Fix MessageCountDetails for Subscriptions** ✅ COMPLETE - Using reflection to set backing fields  
- [x] **Fix connection string validation errors** ✅ COMPLETE - Added Entra ID detection and graceful handling in ServiceBusHelper2, ServiceBusPurger, HandleTopicControl, and HandleQueueControl
- [ ] Replace `QueueClient` with `ServiceBusSender`/`ServiceBusReceiver`
- [ ] Replace `TopicClient` with `ServiceBusSender`
- [ ] Replace `SubscriptionClient` with `ServiceBusReceiver`
- [ ] Update message sending operations
- [ ] Update message receiving operations
- [ ] Update session-based operations

**Files to Review and Update:**
- All queue management methods in `ServiceBusHelper.cs`
- All topic management methods in `ServiceBusHelper.cs`
- All subscription management methods in `ServiceBusHelper.cs`
- Message send/receive operations throughout the codebase

---

## Phase 7: Testing and Validation

### 7.1 Unit Tests
- [ ] Create tests for `AzureIdentityHelper`
- [ ] Create tests for Entra ID authentication flow
- [ ] Update existing ServiceBusHelper tests
- [ ] Add integration tests for resource discovery

### 7.2 Manual Testing Scenarios
- [ ] Test SAS authentication (existing functionality)
- [ ] Test Entra ID authentication with valid credentials
- [ ] Test namespace discovery with multiple subscriptions
- [ ] Test namespace discovery with no access
- [ ] Test authentication failure scenarios
- [ ] Test connection switching between auth methods
- [ ] Test configuration persistence

**Test Files to Create/Update:**
- `src/ServiceBusExplorer.Tests/AzureIdentityHelperTests.cs`
- Update existing test files as needed

---

## Phase 8: Documentation and Polish

### 8.1 User Documentation
- [ ] Update README.md with Entra ID authentication instructions
- [ ] Add authentication method comparison guide
- [ ] Create troubleshooting guide for common issues
- [ ] Add screenshots of new UI elements

### 8.2 Code Documentation
- [ ] Add XML documentation to new public methods
- [ ] Update existing method documentation as needed
- [ ] Add code comments for complex authentication logic

### 8.3 UI Polish
- [ ] Add tooltips for new UI elements
- [ ] Implement proper tab order
- [ ] Add keyboard shortcuts where appropriate
- [ ] Ensure consistent styling with existing UI

---

## Implementation Notes

### Security Considerations
- Token credentials should not be persisted to disk
- Use secure storage mechanisms where needed
- Implement proper token refresh handling
- Add timeout handling for authentication operations

### Backward Compatibility
- Existing SAS-based connections must continue to work
- Configuration file format should support both methods
- UI should default to existing behavior for current users

### Performance Considerations
- Namespace discovery should be asynchronous with progress indication
- Implement caching for discovered namespaces where appropriate
- Add timeout controls for Azure API calls

### Error Handling
- Graceful handling of network connectivity issues
- Clear error messages for authentication failures
- Fallback mechanisms where possible

---

## Completion Checklist

### Phase 1 Complete: ✅
### Phase 2 Complete: ✅  
### Phase 3 Complete: ✅
### Phase 4 Complete: ✅
### Phase 5 Complete: ✅
### Phase 6 Complete: ✅ / ❌
### Phase 7 Complete: ✅ / ❌
### Phase 8 Complete: ✅ / ❌

---

## Ready to Start Implementation? 

When you're ready to begin, we'll start with **Phase 1** by updating the NuGet packages. Each phase builds on the previous one, so we'll work through them systematically.

Let me know when you'd like to begin!
