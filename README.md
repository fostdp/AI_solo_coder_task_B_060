# 抽水蓄能电站状态监测与过渡过程分析系统

## 系统架构

```
┌─────────────────────────────────────────────────────────────────────┐
│                        Docker Compose 编排                          │
│                                                                     │
│  ┌──────────────┐    ┌──────────────┐    ┌───────────────────────┐  │
│  │  Modbus TCP  │    │  TimescaleDB │    │   Eclipse Mosquitto   │  │
│  │  Simulator   │───▶│  (PG16)      │    │   MQTT Broker         │  │
│  │  :502/:8081  │    │  :5432       │    │   :1883/:9001         │  │
│  └──────┬───────┘    └──────▲───────┘    └───────────▲───────────┘  │
│         │                   │                        │              │
│         │ Modbus TCP        │ Npgsql/Dapper          │ MQTTnet      │
│         │                   │                        │ QoS 1       │
│         ▼                   │                        │              │
│  ┌──────────────────────────────────────────────────────────────┐   │
│  │              C# Monitoring Service (.NET 8)                 │   │
│  │                                                              │   │
│  │  ┌────────────┐  Channel  ┌──────────────┐  Channel          │   │
│  │  │ ModbusPoller│─────────▶│DataPersistence│──────▶ TimescaleDB│   │
│  │  │            │─┐         │   Worker      │                   │   │
│  │  └────────────┘ │         └──────────────┘                    │   │
│  │                 │ Channel                                      │   │
│  │                 ▼                                              │   │
│  │  ┌──────────────────┐  Channel  ┌──────────────┐             │   │
│  │  │TransientAnalyzer │─────────▶│AlarmPublisher │──▶ MQTT     │   │
│  │  │ (FFT/调节保证)    │          │(L1/L2/L3)    │             │   │
│  │  └──────────────────┘          └──────────────┘              │   │
│  │                                                              │   │
│  │  OpenTelemetry ──▶ OTLP ──▶ Collector ──▶ Jaeger/Prometheus  │   │
│  │  Gzip/Brotli 响应压缩    静态文件缓存5min                       │   │
│  └──────────────────────────────────────────────────────────────┘   │
│         │                                                            │
│         ▼                                                            │
│  ┌──────────────┐    ┌──────────────┐    ┌──────────────┐          │
│  │  OTel Collector│──▶│  Prometheus  │──▶│   Grafana    │          │
│  │  :4317/:4318  │    │  :9090       │    │  :3000       │          │
│  └──────────────┘    └──────────────┘    └──────────────┘          │
│  ┌──────────────┐                                                   │
│  │    Jaeger     │                                                   │
│  │  :16686       │                                                   │
│  └──────────────┘                                                   │
└─────────────────────────────────────────────────────────────────────┘
```

## 模块通信架构

```
ModbusPoller ──┬── MeasurementBatch Channel ──▶ DataPersistenceWorker ──▶ TimescaleDB
               │                                      │
               │                                      └── AddToBuffer ──▶ TransientAnalysisService
               │
               ├── TransitionDetectedEvent Channel ──▶ TransientAnalyzer
               │                                           │
               │                                           ├── FFT计算 (MathNet.Numerics)
               │                                           └── TransientAnalysisCompletedEvent Channel
               │                                                      │
               └── MeasurementBatch Channel ──▶ AlarmPublisher ◀────────┘
                                                      │
                                                      ├── L1告警 (超限持续)
                                                      ├── L2告警 (调节保证)
                                                      ├── L3告警 (跳机)
                                                      └── MQTT推送 (按机组拆分topic, QoS=1)
```

## 快速部署

### 前置条件

- Docker 24.0+
- Docker Compose V2+
- 至少 4GB 可用内存

### 1. 克隆项目并启动

```bash
cd infrastructure
docker compose up -d
```

### 2. 等待服务就绪

```bash
# 检查所有服务状态
docker compose ps

# 等待TimescaleDB初始化完成
docker compose logs -f timescaledb
# 看到 "database system is ready to accept connections" 后可继续
```

### 3. 访问服务

| 服务 | 地址 | 说明 |
|------|------|------|
| 监控前端 | http://localhost:8080 | 机组剖面图、测点详情、波形频谱 |
| Swagger API | http://localhost:8080/swagger | REST API 文档 |
| Grafana | http://localhost:3000 | 指标仪表盘 (admin/admin) |
| Jaeger | http://localhost:16686 | 链路追踪查询 |
| Prometheus | http://localhost:9090 | 指标采集与查询 |
| 模拟器状态 | http://localhost:8081/api/status | Modbus模拟器状态 |

### 4. 停止服务

```bash
docker compose down
# 保留数据卷
docker compose down -v  # 删除数据卷
```

## Modbus模拟器配置

### 模拟器参数

| 参数 | 默认值 | 环境变量 | 说明 |
|------|--------|----------|------|
| 机组数量 | 4 | - | 4台可逆式水泵水轮机 |
| 每机组测点 | 80 | - | 蜗壳压力、尾水管压力、转速等 |
| 轮询间隔 | 100ms | - | Modbus TCP读取间隔 |
| Modbus端口 | 502 | MODBUS_PORT | TCP监听端口 |
| HTTP API端口 | 8080 | - | 模拟器管理API |

### 正常运行模式

模拟器启动后自动进入正常运行模式：
- 蜗壳压力脉动频率：8.33 Hz (转频)
- 尾水管压力脉动频率：4.17 Hz (涡带频率)
- 高斯白噪声叠加正弦压力脉动
- 导叶开度缓慢趋近目标值

### 注入工况切换（过渡过程）

通过HTTP API触发工况切换：

```bash
# 触发1号机组过渡过程（默认30秒）
curl -X POST http://localhost:8081/api/transient \
  -H "Content-Type: application/json" \
  -d '{"unit_id": 0, "duration": 30.0}'

# 触发3号机组过渡过程（持续60秒）
curl -X POST http://localhost:8081/api/transient \
  -H "Content-Type: application/json" \
  -d '{"unit_id": 2, "duration": 60.0}'
```

过渡过程波形特征：
- **0~15%时间**：快速上升期，蜗壳压力上升25%，转速上升35%
- **15%~40%时间**：峰值期，振动叠加25Hz高频振荡
- **40%~100%时间**：指数衰减期，e^(-3(t-0.4))衰减

### 设置机组工况

```bash
# 设置1号机组为发电工况
curl -X POST http://localhost:8081/api/condition \
  -H "Content-Type: application/json" \
  -d '{"unit_id": 0, "condition": 1}'

# 工况编码：0=停机, 1=发电, 2=抽水, 3=调相
```

### 查询模拟器状态

```bash
curl http://localhost:8081/api/status
```

## 监控体系

### OpenTelemetry 链路追踪

C#服务集成了OpenTelemetry，自动采集以下链路：

| 链路 | Source | 关键Tag |
|------|--------|---------|
| HTTP请求 | AspNetCore | http.method, http.url, http.status_code |
| 数据库操作 | SqlClient | db.system, db.statement |
| 批量入库 | DataPersistence | batch.size |
| Modbus轮询 | ModbusPoller | (自定义Activity) |
| 过渡过程分析 | TransientAnalyzer | (自定义Activity) |
| 告警推送 | AlarmPublisher | (自定义Activity) |

### 自定义指标

| 指标名 | 类型 | 单位 | 说明 |
|--------|------|------|------|
| modbus.read.total | Counter | 次 | Modbus读取总次数 |
| modbus.read.errors | Counter | 次 | Modbus读取错误次数 |
| modbus.read.duration | Histogram | ms | 单次读取耗时 |
| transient.detected | Counter | 次 | 过渡过程检测次数 |
| fft.calculations | Counter | 次 | FFT计算次数 |
| fft.calculation.duration | Histogram | ms | FFT计算耗时 |
| alarm.triggered | Counter | 次 | 告警触发次数 (tag: level) |
| mqtt.published | Counter | 次 | MQTT消息发布次数 |
| mqtt.publish.errors | Counter | 次 | MQTT发布失败次数 |
| db.points.written | Counter | 条 | 数据库写入条数 |
| db.write.duration | Histogram | ms | 批量写入耗时 |

### Jaeger 查询

1. 访问 http://localhost:16686
2. Service 选择 `pumped-storage-monitor`
3. 可按 Operation 过滤：`POST /api/units/{id}/status`、`GET /api/alarms` 等

## TimescaleDB 配置

### 自动压缩策略

| 表 | 压缩延迟 | 分区键 | 排序键 |
|----|----------|--------|--------|
| measurement_data | 7天 | point_id | timestamp DESC |
| alarm_events | 30天 | unit_id | start_time DESC |
| transient_analysis_results | 30天 | unit_id | analysis_time DESC |

### 数据保留策略

| 表 | 保留期 |
|----|--------|
| measurement_data | 90天 |
| alarm_events | 365天 |

### 连续聚合

`current_values` 物化视图每5分钟自动刷新，提供实时最新测点值。

## MQTT Broker 配置

### Mosquitto 关键配置

| 配置项 | 值 | 说明 |
|--------|-----|------|
| persistence | true | 持久化会话 |
| autosave_interval | 60s | 自动保存间隔 |
| max_keepalive | 65535 | 最大心跳间隔 |
| max_inflight_messages | 20 | 在途消息上限 |
| listener 1883 | MQTT | TCP端口 |
| listener 9001 | WebSocket | WS端口 |

### C# 客户端遗嘱消息

- **遗嘱Topic**: `pumped_storage/alarm/system/status`
- **遗嘱Payload**: `{"Service":"PumpedStorageMonitor","Status":"offline","Timestamp":"..."}`
- **遗嘱QoS**: 1 (AtLeastOnce)
- **遗嘱Retain**: true
- **上线Payload**: `{"Service":"PumpedStorageMonitor","Status":"online","Timestamp":"..."}`
- **Session Expiry**: 3600秒
- **Clean Session**: false（保留会话）

### 告警Topic结构

```
pumped_storage/alarm/unit{unitId}/alarms   # QoS 1, 按机组拆分
pumped_storage/alarm/system/status          # Retain, 遗嘱/在线状态
```

## 前端优化

### Gzip/Brotli 响应压缩

C#服务启用双层压缩：
- **Brotli**: CompressionLevel.Fastest（优先级高，压缩比好）
- **Gzip**: CompressionLevel.Optimal（兼容回退）

压缩覆盖的MIME类型：
- text/html, text/css, text/javascript
- application/javascript, application/json
- image/svg+xml, text/plain

### 静态文件缓存

- Cache-Control: public, max-age=300（5分钟浏览器缓存）

## 环境变量配置

### C# 监控服务

| 变量 | 默认值 | 说明 |
|------|--------|------|
| ASPNETCORE_URLS | http://+:8080 | 监听地址 |
| ASPNETCORE_ENVIRONMENT | Production | 运行环境 |
| ConnectionStrings__TimescaleDB | - | 数据库连接串 |
| Modbus__Host | modbus-simulator | Modbus主机 |
| Modbus__Port | 502 | Modbus端口 |
| MQTT__Broker | mosquitto | MQTT主机 |
| MQTT__Port | 1883 | MQTT端口 |
| OTEL_EXPORTER_OTLP_ENDPOINT | - | OTLP导出端点 |
| OTEL_SERVICE_NAME | pumped-storage-monitor | 服务名 |

### 数据库密码

```bash
# .env 文件
DB_PASSWORD=your_secure_password
GRAFANA_PASSWORD=your_grafana_password
```

## 项目目录结构

```
├── backend/
│   ├── Dockerfile                          # .NET多阶段构建
│   ├── .dockerignore
│   └── PumpedStorageMonitoring/
│       ├── Program.cs                      # DI/OpenTelemetry/Gzip配置
│       ├── PumpedStorageMonitoring.csproj  # NuGet包引用
│       ├── appsettings.json               # 应用配置(含机组级阈值)
│       ├── Configuration/
│       │   ├── GuaranteeThresholds.cs      # 配置类
│       │   └── Telemetry.cs                # ActivitySource + Meter
│       ├── Channels/
│       │   └── DataContracts.cs            # Channel通信契约
│       ├── Modules/
│       │   ├── ModbusPoller.cs             # Modbus轮询模块
│       │   ├── TransientAnalyzer.cs        # 过渡过程分析模块
│       │   ├── AlarmPublisher.cs           # 告警推送模块
│       │   └── DataPersistenceWorker.cs    # 数据持久化模块
│       ├── Services/
│       │   ├── ModbusTcpService.cs         # Modbus TCP通信
│       │   ├── TransientAnalysisService.cs # FFT/调节保证
│       │   ├── AlarmService.cs             # 告警逻辑(API)
│       │   ├── MqttService.cs              # MQTT推送(遗嘱)
│       │   └── DataStorageService.cs       # 数据存储
│       └── wwwroot/
│           ├── js/
│           │   ├── ProfileCanvas.js        # 剖面图组件
│           │   ├── ThumbnailGrid.js        # 缩略图网格组件
│           │   ├── chart.js                # 波形/频谱图
│           │   ├── api.js                  # API封装
│           │   └── app.js                  # 主应用逻辑
│           └── css/style.css
├── database/
│   ├── init_timescaledb.sql               # 建表+初始数据
│   └── init_compression.sql               # 压缩/保留策略
├── simulator/
│   ├── Dockerfile                          # Python模拟器镜像
│   └── modbus_simulator.py                # Modbus TCP模拟器
└── infrastructure/
    ├── docker-compose.yml                  # 容器编排
    ├── mosquitto/
    │   └── mosquitto.conf                  # MQTT Broker配置
    ├── otel-collector/
    │   └── otel-collector-config.yaml      # OTel Collector配置
    └── prometheus/
        └── prometheus.yml                  # Prometheus采集配置
```
