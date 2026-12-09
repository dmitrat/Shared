# Moving to Shared.Intelligence 3.x

Before 3.0.0 every public type of a package lived in its root namespace (`OutWit.Shared.Intelligence.Providers`,
`OutWit.Shared.Intelligence.Tools`, `OutWit.Shared.Intelligence.Agent`). From 3.0.0 they live by kind, as in
OutWit.Common: `Interfaces`, `Model` (data and its enumerations), `Exceptions`, `Utils` (rules and helpers), and
`Schema` in Tools. The names of the types did not change; a consumer changes its `using` lines, and a plugin built
against an earlier version is rebuilt (the change breaks binary compatibility). The providers, their factories and
their plugins stay in their packages' root namespaces.

Every public type and where it lives in 3.x:

## OutWit.Shared.Intelligence.Providers

| Type | Namespace |
|---|---|
| `IntelligenceKeySourceFixed` | `OutWit.Shared.Intelligence.Providers` |
| `IntelligenceStreamAssembler` | `OutWit.Shared.Intelligence.Providers` |
| `IntelligenceCapabilityException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IntelligenceEnvelopeException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IntelligenceTransportException` | `OutWit.Shared.Intelligence.Providers.Exceptions` |
| `IIntelligenceConversationProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceKeySource` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProviderFactory` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceProviderPlugin` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IIntelligenceStreamingProvider` | `OutWit.Shared.Intelligence.Providers.Interfaces` |
| `IntelligenceCapabilities` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapability` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapabilitySource` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceCapabilityState` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConnection` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationRequest` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationResponse` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationStopKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceDescriptor` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceImagePart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceMessage` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligencePart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceReasoning` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceRequest` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceResponse` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceRole` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStopKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStreamEvent` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceStreamEventKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceTextPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolCallPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolChoice` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolChoiceKind` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolDeclaration` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceToolResultPart` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceTransportErrorCode` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceUsage` | `OutWit.Shared.Intelligence.Providers.Model` |
| `IntelligenceConversationCheck` | `OutWit.Shared.Intelligence.Providers.Utils` |
| `IntelligenceModelId` | `OutWit.Shared.Intelligence.Providers.Utils` |

## OutWit.Shared.Intelligence.Tools

| Type | Namespace |
|---|---|
| `IntelligenceToolDispatcher` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolHandlerJson` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolPolicyAllowAll` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolRegistry` | `OutWit.Shared.Intelligence.Tools` |
| `IntelligenceToolCollisionException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IntelligenceToolRefusedException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IntelligenceToolSchemaException` | `OutWit.Shared.Intelligence.Tools.Exceptions` |
| `IIntelligenceToolDispatcher` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolHandler` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolPolicy` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IIntelligenceToolRegistry` | `OutWit.Shared.Intelligence.Tools.Interfaces` |
| `IntelligenceToolAffinity` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolApproval` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolCatalog` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolCatalogEntry` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolContribution` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDataClass` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDecision` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDecisionKind` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolDefinition` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolEffect` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolInvocation` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolJsonPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolReplay` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolResult` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolStatus` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolStep` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolTextPart` | `OutWit.Shared.Intelligence.Tools.Model` |
| `IntelligenceToolSchema` | `OutWit.Shared.Intelligence.Tools.Schema` |
| `IntelligenceToolName` | `OutWit.Shared.Intelligence.Tools.Utils` |

## OutWit.Shared.Intelligence.Agent

| Type | Namespace |
|---|---|
| `IntelligenceAgentRuntime` | `OutWit.Shared.Intelligence.Agent` |
| `IIntelligenceAgentRuntime` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceAgentSession` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceApprovalBroker` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IIntelligenceContextProvider` | `OutWit.Shared.Intelligence.Agent.Interfaces` |
| `IntelligenceAgentBudget` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentEvent` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentEventKind` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceAgentSessionOptions` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceApprovalRequest` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceContextSnapshot` | `OutWit.Shared.Intelligence.Agent.Model` |
| `IntelligenceUserTurn` | `OutWit.Shared.Intelligence.Agent.Model` |
