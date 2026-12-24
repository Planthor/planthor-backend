"""Generates the planthor-backend Grafana dashboard.

Run from the repo root:
    python3 deploy/k8s/tools/grafana/generate-dashboard.py
Writes deploy/k8s/overlays/production/dashboards/planthor-backend.json (or the path in argv[1]).
"""
import json
import sys
from pathlib import Path

DEFAULT_OUT = (Path(__file__).resolve().parents[2]
               / "overlays/production/dashboards/planthor-backend.json")

DS = {"type": "prometheus", "uid": "${datasource}"}
NS = 'namespace="$namespace"'
# App HTTP series: skip health probes; unmatched routes (404s, /metrics) have no http_route.
HTTP = f'{NS}, job="planthor-backend", http_route!~"^(|/v1/healthz)$"'
APP = f'{NS}, job="planthor-backend"'
API_C = f'{NS}, pod=~"planthor-backend-.*", container="api"'
PG_C = f'{NS}, pod=~"quartz-postgres-.*", container="postgres"'

panels = []
_id = 0
_y = 0


def nid():
    global _id
    _id += 1
    return _id


def row(title):
    global _y
    panels.append({"type": "row", "id": nid(), "title": title, "collapsed": False,
                   "gridPos": {"h": 1, "w": 24, "x": 0, "y": _y}, "panels": []})
    _y += 1


def target(expr, legend="", ref="A", instant=False):
    t = {"datasource": DS, "expr": expr, "legendFormat": legend, "refId": ref}
    if instant:
        t["instant"] = True
        t["range"] = False
    return t


def stat(title, expr, x, w, unit="short", thresholds=None, decimals=None, desc=""):
    steps = thresholds or [{"color": "green", "value": None}]
    p = {
        "type": "stat", "id": nid(), "title": title, "description": desc, "datasource": DS,
        "gridPos": {"h": 4, "w": w, "x": x, "y": _y},
        "targets": [target(expr)],
        "fieldConfig": {"defaults": {"unit": unit, "thresholds": {"mode": "absolute", "steps": steps},
                                     "color": {"mode": "thresholds"}, "noValue": "–"},
                        "overrides": []},
        "options": {"reduceOptions": {"calcs": ["lastNotNull"], "fields": "", "values": False},
                    "colorMode": "background", "graphMode": "area", "textMode": "value",
                    "justifyMode": "center", "orientation": "auto"},
    }
    if decimals is not None:
        p["fieldConfig"]["defaults"]["decimals"] = decimals
    panels.append(p)


def ts(title, targets, x, w, unit="short", h=8, stack=False, desc="", minv=None, overrides=None):
    custom = {"drawStyle": "line", "lineWidth": 1, "fillOpacity": 10, "showPoints": "never",
              "spanNulls": False, "stacking": {"mode": "normal" if stack else "none", "group": "A"}}
    defaults = {"unit": unit, "custom": custom, "color": {"mode": "palette-classic"}}
    if minv is not None:
        defaults["min"] = minv
    panels.append({
        "type": "timeseries", "id": nid(), "title": title, "description": desc, "datasource": DS,
        "gridPos": {"h": h, "w": w, "x": x, "y": _y},
        "targets": [target(e, l, chr(65 + i)) for i, (e, l) in enumerate(targets)],
        "fieldConfig": {"defaults": defaults, "overrides": overrides or []},
        "options": {"legend": {"displayMode": "table", "placement": "bottom",
                               "calcs": ["mean", "max", "lastNotNull"]},
                    "tooltip": {"mode": "multi", "sort": "desc"}},
    })


def advance(h):
    global _y
    _y += h


RED_AT = lambda v: [{"color": "green", "value": None}, {"color": "red", "value": v}]

# ---------------------------------------------------------------- Overview
row("Overview")
stat("API pods ready",
     f'sum(kube_deployment_status_replicas_available{{{NS}, deployment="planthor-backend"}})'
     f' / sum(kube_deployment_spec_replicas{{{NS}, deployment="planthor-backend"}})',
     0, 4, "percentunit",
     [{"color": "red", "value": None}, {"color": "orange", "value": 0.5}, {"color": "green", "value": 1}],
     desc="Available / desired replicas of the planthor-backend Deployment.")
stat("Quartz Postgres ready",
     f'sum(kube_statefulset_status_replicas_ready{{{NS}, statefulset="quartz-postgres"}})',
     4, 4, "short", [{"color": "red", "value": None}, {"color": "green", "value": 1}])
stat("Restarts (1h)",
     f'sum(increase(kube_pod_container_status_restarts_total{{{NS}}}[1h]))',
     8, 4, "short", [{"color": "green", "value": None}, {"color": "orange", "value": 1},
                     {"color": "red", "value": 3}], decimals=0)
stat("Requests / s",
     f'sum(rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__rate_interval]))',
     12, 4, "reqps", decimals=2, desc="Excludes health probes and unmatched routes.")
stat("5xx ratio",
     f'sum(rate(http_server_request_duration_seconds_count{{{HTTP}, http_response_status_code=~"5.."}}[$__rate_interval]))'
     f' / sum(rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__rate_interval]))',
     16, 4, "percentunit", [{"color": "green", "value": None}, {"color": "orange", "value": 0.01},
                            {"color": "red", "value": 0.05}], decimals=2)
stat("p95 latency",
     f'histogram_quantile(0.95, sum by (le) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__rate_interval])))',
     20, 4, "s", [{"color": "green", "value": None}, {"color": "orange", "value": 0.5},
                  {"color": "red", "value": 1}], decimals=3)
advance(4)

# ---------------------------------------------------------------- HTTP server
row("HTTP server (OpenTelemetry)")
ts("Requests / s by route",
   [(f'sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__rate_interval]))',
     "{{http_request_method}} {{http_route}}")], 0, 12, "reqps", stack=True)
ts("Requests / s by status",
   [(f'sum by (http_response_status_code) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__rate_interval]))',
     "{{http_response_status_code}}")], 12, 12, "reqps", stack=True,
   overrides=[{"matcher": {"id": "byRegexp", "options": "5.."},
               "properties": [{"id": "color", "value": {"mode": "fixed", "fixedColor": "red"}}]},
              {"matcher": {"id": "byRegexp", "options": "4.."},
               "properties": [{"id": "color", "value": {"mode": "fixed", "fixedColor": "orange"}}]}])
advance(8)
ts("Latency (all routes)",
   [(f'histogram_quantile({q}, sum by (le) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__rate_interval])))',
     f"p{int(q * 100)}") for q in (0.5, 0.95, 0.99)], 0, 12, "s", minv=0)
ts("p95 latency by route",
   [(f'histogram_quantile(0.95, sum by (le, http_route) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__rate_interval])))',
     "{{http_route}}")], 12, 12, "s", minv=0)
advance(8)

# ---------------------------------------------------------------- HTTP client
row("Outbound HTTP (Strava, Keycloak, storage)")
ts("Outbound requests / s by host",
   [(f'sum by (server_address, http_response_status_code) (rate(http_client_request_duration_seconds_count{{{APP}}}[$__rate_interval]))',
     "{{server_address}} {{http_response_status_code}}")], 0, 12, "reqps", stack=True)
ts("Outbound p95 latency by host",
   [(f'histogram_quantile(0.95, sum by (le, server_address) (rate(http_client_request_duration_seconds_bucket{{{APP}}}[$__rate_interval])))',
     "{{server_address}}")], 12, 12, "s", minv=0)
advance(8)

# ---------------------------------------------------------------- .NET runtime
row(".NET runtime")
ts("Memory",
   [(f'sum by (pod) (dotnet_process_memory_working_set_bytes{{{APP}}})', "working set {{pod}}"),
    (f'sum by (pod) (dotnet_gc_last_collection_heap_size_bytes{{{APP}}})', "GC heap {{pod}}")],
   0, 8, "bytes", minv=0)
ts("GC collections / s",
   [(f'sum by (gc_heap_generation) (rate(dotnet_gc_collections_total{{{APP}}}[$__rate_interval]))',
     "{{gc_heap_generation}}")], 8, 8, "ops", stack=True)
ts("GC pause time",
   [(f'sum by (pod) (rate(dotnet_gc_pause_time_seconds_total{{{APP}}}[$__rate_interval]))', "{{pod}}")],
   16, 8, "percentunit", minv=0, desc="Share of wall time spent paused in GC.")
advance(8)
ts("Thread pool",
   [(f'sum by (pod) (dotnet_thread_pool_thread_count{{{APP}}})', "threads {{pod}}"),
    (f'sum by (pod) (dotnet_thread_pool_queue_length{{{APP}}})', "queue {{pod}}")],
   0, 8, "short", minv=0)
ts("Exceptions / s",
   [(f'sum by (error_type) (rate(dotnet_exceptions_total{{{APP}}}[$__rate_interval]))', "{{error_type}}")],
   8, 8, "ops", stack=True)
ts("Process CPU",
   [(f'sum by (pod) (rate(dotnet_process_cpu_time_seconds_total{{{APP}}}[$__rate_interval]))', "{{pod}}")],
   16, 8, "cores", minv=0)
advance(8)

# ---------------------------------------------------------------- Pods
row("API pods (Kubernetes)")
ts("CPU",
   [(f'sum by (pod) (rate(container_cpu_usage_seconds_total{{{API_C}}}[$__rate_interval]))', "{{pod}}"),
    (f'max(kube_pod_container_resource_requests{{{NS}, container="api", resource="cpu"}})', "request")],
   0, 8, "cores", minv=0,
   overrides=[{"matcher": {"id": "byName", "options": "request"},
               "properties": [{"id": "custom.lineStyle", "value": {"fill": "dash", "dash": [10, 10]}},
                              {"id": "color", "value": {"mode": "fixed", "fixedColor": "orange"}}]}])
ts("Memory working set",
   [(f'sum by (pod) (container_memory_working_set_bytes{{{API_C}}})', "{{pod}}"),
    (f'max(kube_pod_container_resource_limits{{{NS}, container="api", resource="memory"}})', "limit")],
   8, 8, "bytes", minv=0,
   overrides=[{"matcher": {"id": "byName", "options": "limit"},
               "properties": [{"id": "custom.lineStyle", "value": {"fill": "dash", "dash": [10, 10]}},
                              {"id": "color", "value": {"mode": "fixed", "fixedColor": "red"}}]}])
ts("Network",
   [(f'sum by (pod) (rate(container_network_receive_bytes_total{{{NS}, pod=~"planthor-backend-.*"}}[$__rate_interval]))', "rx {{pod}}"),
    (f'-sum by (pod) (rate(container_network_transmit_bytes_total{{{NS}, pod=~"planthor-backend-.*"}}[$__rate_interval]))', "tx {{pod}}")],
   16, 8, "Bps", desc="Receive up, transmit down.")
advance(8)
ts("Container restarts",
   [(f'sum by (pod, container) (increase(kube_pod_container_status_restarts_total{{{NS}}}[$__rate_interval]))',
     "{{pod}}/{{container}}")], 0, 12, "short", minv=0)
ts("Pods not ready",
   [(f'sum by (pod) (1 - kube_pod_container_status_ready{{{NS}}})', "{{pod}}")], 12, 12, "short", minv=0)
advance(8)

# ---------------------------------------------------------------- Postgres
row("Quartz PostgreSQL")
ts("CPU / memory",
   [(f'sum(rate(container_cpu_usage_seconds_total{{{PG_C}}}[$__rate_interval]))', "cpu (cores)"),
    (f'sum(container_memory_working_set_bytes{{{PG_C}}})', "memory")],
   0, 8, "cores", minv=0,
   overrides=[{"matcher": {"id": "byName", "options": "memory"},
               "properties": [{"id": "unit", "value": "bytes"},
                              {"id": "custom.axisPlacement", "value": "right"}]}])
ts("Disk I/O",
   [(f'sum(rate(container_fs_reads_bytes_total{{{PG_C}}}[$__rate_interval]))', "read"),
    (f'-sum(rate(container_fs_writes_bytes_total{{{PG_C}}}[$__rate_interval]))', "write")],
   8, 8, "Bps", desc="Read up, write down.")
panels.append({
    "type": "gauge", "id": nid(), "title": "PVC usage", "datasource": DS,
    "gridPos": {"h": 8, "w": 8, "x": 16, "y": _y},
    "targets": [target(
        f'max by (persistentvolumeclaim) (kubelet_volume_stats_used_bytes{{{NS}}})'
        f' / max by (persistentvolumeclaim) (kubelet_volume_stats_capacity_bytes{{{NS}}})',
        "{{persistentvolumeclaim}}")],
    "fieldConfig": {"defaults": {"unit": "percentunit", "min": 0, "max": 1,
                                 "thresholds": {"mode": "absolute", "steps": [
                                     {"color": "green", "value": None},
                                     {"color": "orange", "value": 0.7},
                                     {"color": "red", "value": 0.85}]}},
                    "overrides": []},
    "options": {"reduceOptions": {"calcs": ["lastNotNull"], "fields": "", "values": False},
                "showThresholdLabels": False, "showThresholdMarkers": True},
})
advance(8)

dashboard = {
    "uid": "planthor-backend",
    "title": "Planthor Backend",
    "description": "planthor-backend namespace: API (OpenTelemetry), .NET runtime, pods, Quartz PostgreSQL.",
    "tags": ["planthor", "dotnet", "kubernetes"],
    "timezone": "browser",
    "editable": True,
    "graphTooltip": 1,
    "refresh": "1m",
    "schemaVersion": 39,
    "version": 1,
    "time": {"from": "now-6h", "to": "now"},
    "templating": {"list": [
        {"type": "datasource", "name": "datasource", "label": "Data source", "query": "prometheus",
         "current": {"text": "Prometheus", "value": "prometheus"}, "hide": 0},
        {"type": "query", "name": "namespace", "label": "Namespace", "datasource": DS,
         "query": {"query": "label_values(kube_pod_info, namespace)", "refId": "ns"},
         "definition": "label_values(kube_pod_info, namespace)",
         "current": {"text": "planthor-backend", "value": "planthor-backend"},
         "refresh": 1, "sort": 1, "hide": 0},
    ]},
    "annotations": {"list": [{
        "builtIn": 1, "datasource": {"type": "grafana", "uid": "-- Grafana --"}, "enable": True,
        "hide": True, "iconColor": "rgba(0, 211, 255, 1)", "name": "Annotations & Alerts",
        "type": "dashboard"}]},
    "links": [],
    "panels": panels,
}

out = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_OUT
with open(out, "w") as f:
    json.dump(dashboard, f, indent=2)
    f.write("\n")
print(f"{len(panels)} panels")
