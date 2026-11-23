namespace OpenRedfish.Core.Tests;

public sealed partial class IrContractTests
{
    private static readonly (string Name, string Content)[] Baseline =
    [
        ("resources.ir.yaml", BaselineResources),
        ("operations.ir.yaml", BaselineOperations),
        ("quirks.ir.yaml", BaselineQuirks),
        ("scenarios.ir.yaml", BaselineScenarios),
    ];

    private const string BaselineResources = """
        ir_version: 0.2.0
        kind: resources
        resources:
          - name: ServiceRoot
            odata_type: "#ServiceRoot.v1_22_0.ServiceRoot"
            description: "Service root used by the contract tests."
            uri_template: /redfish/v1
            is_singleton: true
            preserve_oem: true
            fields:
              - { name: Id, json_path: Id, type: string, read_only: true, required: true, description: "Identifier of the service root." }
              - { name: RedfishVersion, json_path: RedfishVersion, type: string, read_only: true, required: true, description: "Protocol version reported by the service." }
          - name: Session
            odata_type: "#Session.v1_9_0.Session"
            description: "Authenticated session used by the contract tests."
            uri_template: /redfish/v1/SessionService/Sessions/{SessionId}
            collection_uri_template: /redfish/v1/SessionService/Sessions
            preserve_oem: true
            fields:
              - { name: Id, json_path: Id, type: string, read_only: true, required: true, description: "Session identifier." }
              - { name: UserName, json_path: UserName, type: string, read_only: true, description: "Account authenticated by the session." }
        """;

    private const string BaselineOperations = """
        ir_version: 0.2.0
        kind: operations
        operations:
          - id: connect-session
            ps_cmdlet: Connect-Redfish
            summary: "Create an authenticated session."
            http_method: POST
            uri_template: /redfish/v1/SessionService/Sessions
            is_mutating: true
            teardown: false
            requires_etag: false
            is_async_202: false
            supports_should_process: true
            session_effect: creates
            output_resource: Session
            output_cardinality: single
            input_params:
              - { name: ComputerName, type: string, required: true, position: 0, description: "Host name of the Redfish service." }
          - id: disconnect-session
            ps_cmdlet: Disconnect-Redfish
            summary: "Delete the authenticated session."
            http_method: DELETE
            uri_template: /redfish/v1/SessionService/Sessions/{SessionId}
            path_params:
              - { placeholder: SessionId, from: Session, extract: Id }
            is_mutating: true
            teardown: true
            requires_etag: false
            is_async_202: false
            supports_should_process: false
            session_effect: destroys
            output_resource: null
            output_cardinality: none
            input_params:
              - { name: Session, type: pscustomobject, required: true, is_session: true, position: 0, description: "Session returned by Connect-Redfish." }
          - id: get-root
            ps_cmdlet: Get-RedfishRoot
            summary: "Read the service root document."
            http_method: GET
            uri_template: /redfish/v1
            is_mutating: false
            teardown: false
            requires_etag: false
            is_async_202: false
            supports_should_process: false
            output_resource: ServiceRoot
            related_quirks: [transient-503-retry]
            input_params:
              - { name: Session, type: pscustomobject, required: false, is_session: true, description: "Target session." }
        """;

    private const string BaselineQuirks = """
        ir_version: 0.2.0
        kind: quirks
        quirks:
          - id: transient-503-retry
            description: "Retry transient backpressure responses with backoff."
            vendor_match: "*"
            trigger: { phase: response, http_status_in: [429, 503] }
            action: retry_backoff
            max_retries: 2
            retry_on_methods: [GET]
            backoff: { strategy: exponential, base_ms: 250, max_ms: 8000 }
        """;

    private const string BaselineScenarios = """
        ir_version: 0.2.0
        kind: scenarios
        scenarios:
          - id: root-oem-preserved
            title: "OEM properties survive fixture replay"
            tier: 1
            given:
              - { kind: fixture, path: tests/fixtures/service-root.json }
            when:
              - { kind: replay }
            then:
              - { kind: json_path, path: $.RedfishVersion, equals: "1.22.0" }
          - id: session-round-trip-no-leak
            title: "Session creation and teardown leak nothing"
            tier: 2
            given:
              - { kind: emulator, mockup: Redfish }
            when:
              - { kind: operation, operation_id: connect-session }
              - { kind: operation, operation_id: disconnect-session }
            then:
              - { kind: no_leaked_sessions }
        """;
}
