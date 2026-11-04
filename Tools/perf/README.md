# 性能分析脚本

配合 `Assets/Spikes/Perf/PerfCaptureRecorder.cs`（头显端逐帧 CSV）和 `pico-cli perf trace record`（Perfetto trace）使用。流程和结论见 `Docs/PicoSwan-Perf-Optimization.md`。

| 文件 | 用途 |
|---|---|
| `csv_stats.py` | 只看头显 CSV：按同屏特效分组统计帧时间、首发尖峰、最慢帧。`python3 -I csv_stats.py perf_xxx.csv` |
| `trace_frames.sql` | 从导出的 trace SQLite 里抽出逐帧主线程分段、GPU fence 等待、GPU 频率。先把文件里的 `OUT` 换成输出目录，再 `sqlite3 trace.db < trace_frames.sql` |
| `join_trace_csv.py` | 按启动卡顿帧对齐 trace 和 CSV，输出每种特效组合的 CPU 分段与 GPU 时间。`python3 -I join_trace_csv.py <OUT> perf_xxx.csv` |

trace 很大时（10 分钟约 4 GB），`pico-cli perf trace load` 会在 30 秒超时。改用：

```bash
trace_processor_shell -e trace.db trace.perfetto-trace
```

导出的数据库约为 trace 的 3 倍大，放在临时目录，用完删除。导出库里的视图依赖 trace_processor 的内置函数，在 sqlite3 里查询要用 `__intrinsic_*` 表。
