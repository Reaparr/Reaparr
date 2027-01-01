namespace Reaparr.Domain;

/// <summary>
/// Defines shared business-event property names and trace tags. The telemetry facade uses these keys,
/// including the nested feature groups, when constructing telemetry payloads.
/// </summary>
public static partial class TelemetryProperty
{
    public const string Action = "action";
    public const string Outcome = "outcome";
    public const string Stage = "stage";
    public const string CallerFile = "caller_file";
    public const string CallerMember = "caller_member";
    public const string CallerLine = "caller_line";
    public const string Trigger = "trigger";
    public const string Scope = "scope";
    public const string Mode = "mode";
    public const string Method = "method";
    public const string Health = "health";
    public const string Status = "status";
    public const string Origin = "origin";
    public const string BuildDate = "build_date";
    public const string ReleaseVersion = "$app_version";
    public const string RuntimeMode = "runtime_mode";
    public const string Platform = "platform";
    public const string HostPlatform = "host_platform";
    public const string HostPlatformSource = "host_platform_source";
    public const string RuntimeIdentifier = "runtime_identifier";
    public const string TelemetryName = "telemetry_name";
    public const string Provider = "provider";
    public const string AccountId = "account_id";
    public const string ServerId = "server_id";
    public const string LibraryId = "library_id";
    public const string FolderId = "folder_id";
    public const string IntegrationId = "integration_id";
    public const string MediaId = "media_id";
    public const string MediaType = "media_type";
    public const string DataId = "data_id";
    public const string PartId = "part_id";
    public const string TaskId = "task_id";
    public const string TaskCount = "task_count";
    public const string RefreshRunId = "refresh_run_id";
    public const string CreatedAt = "created_at";
    public const string JobName = "job_name";
    public const string FireInstanceId = "fire_instance_id";
    public const string FileSize = "file_size";
    public const string HasQuery = "has_query";
    public const string Page = "page";
    public const string PageSize = "page_size";
    public const string ReturnedItemCount = "returned_item_count";
    public const string TotalCount = "total_count";
    public const string TotalBytes = "total_bytes";
    public const string MatchedCount = "matched_count";
    public const string DeletedCount = "deleted_count";
    public const string DeleteFiles = "delete_files";
    public const string HttpMethod = "http_method";
    public const string HttpRoute = "http_route";
    public const string HttpStatusCode = "http_status_code";
    public const string NotificationEvent = "notification_event";
    public const string HResult = "hresult";
    public const string ExceptionStackTraces = "exception_stack_traces";
    public const string HttpRequestError = "http_request_error";
    public const string SocketError = "socket_error";
    public const string JsonLine = "json_line";
    public const string JsonBytePosition = "json_byte_position";
}
