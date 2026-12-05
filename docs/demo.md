# 边缘节点部署手册

本文覆盖 2026 年 Q4 三个边缘集群的上线流程。改动前请先读 [回滚](#四回滚) 一节——生产环境的每一步都可以倒回去，前提是你知道倒回哪里。

---

## 一、上线前检查

部署脚本会拒绝执行，直到下面四项全部通过。跳过检查的快捷参数只在内网灰度集群上开放。

| 检查项 | 命令 | 通过标准 |
|--------|------|----------|
| 配置校验 | `node verify --strict` | 0 个 error，warning 不超过 5 个 |
| 证书有效期 | `cert check --days 30` | 三个域名的剩余天数都大于 30 |
| 依赖版本 | `lock diff origin/main` | 无高危升级，锁文件无冲突 |
| 磁盘余量 | `df -h /data` | 可用空间大于 200 GB |

磁盘这一项最容易翻车。上次灰度集群就是日志目录把 `/data` 吃满，部署进程写元数据写到一半失败，节点起来之后一直报 `ENOSPC`。

## 二、发布流程

### 2.1 分批策略

一共四批，前两批在灰度集群，后两批进生产。**每批之间必须等满 15 分钟**，让监控把慢请求的指标收上来。

- **第一批**：1 个节点，只放内部流量
- **第二批**：10% 生产流量
- **第三批**：50%
- **第四批**：全量

### 2.2 配置下发

```bash
# 下发前先把当前配置存一份，回滚时用
sudo nginx -T > /etc/nginx/backup-$(date +%Y%m%d-%H%M).conf

# 校验语法，不通过就别 reload
sudo nginx -t -c /etc/nginx/nginx.conf

# 平滑重载，不断连接
sudo nginx -s reload
```

配置里最容易写错的是超时和重试这两组参数：

```yaml
upstream edge_backend {
    server 10.20.1.11:8080 weight=5 max_fails=2 fail_timeout=30s;
    server 10.20.1.12:8080 weight=5 max_fails=2 fail_timeout=30s;
    server 10.20.1.13:8080 backup;
    keepalive 64;
}

# 超时要小于上游的超时，否则重试没有意义
proxy_connect_timeout 3s;
proxy_read_timeout   30s;
proxy_next_upstream  error timeout http_502 http_503;
```

### 2.3 流量切换

切换脚本在 `tools/switch.py`，它做三件事：改权重、等收敛、核对两个集群的 P99 差距。三者都过了才算切完。

> 如果 P99 差距超过 15%，脚本会自动把权重退回去，然后退出码 2 结束。看到退出码 2，先看脚本输出的 diff，别急着重跑——重跑只会把同样的问题再犯一遍。

## 三、监控与告警

### 3.1 必看面板

上线期间最多盯这四个，别的一个都别看：

1. **请求成功率** —— 低于 99.5% 立刻停
2. **P99 延迟** —— 超过基线 1.5 倍立刻停
3. **错误日志速率** —— 每分钟超过 20 条立刻停
4. **队列积压** —— 持续增长超过 5 分钟立刻停

### 3.2 告警静默

切换窗口内会静默掉预期的告警，窗口结束后自动恢复。静默规则按集群 ID 匹配，**不要用节点标签**——标签会被复用，一静默就是一片。

```javascript
// 静默规则：只按集群 ID 匹配，30 分钟后自动过期
const silence = {
  match: { cluster: "^edge-prod-[123]$" },
  startsAt: new Date().toISOString(),
  endsAt: new Date(Date.now() + 30 * 60 * 1000).toISOString(),
  createdBy: "deploy-bot",
  comment: "Q4 上线窗口",
};
```

## 四、回滚

回滚分三档，按代价从小到大。

1. **只回流量** —— 权重改回 0，30 秒生效，最安全
2. **只回配置** —— 用 2.2 存下来的备份覆盖，reload 完事
3. **回版本** —— 换镜像 tag，重新拉一次

第三档最慢，一般要 4 到 6 分钟。**如果前两档能解决，就别用第三档**。

~~~text
回滚决策树

流量异常？──是──> 权重归零（30s）
    │
    否
    │
配置改动后出现的？──是──> 覆盖配置 + reload（1min）
    │
    否
    │
    └──> 换回旧镜像（4-6min）
~~~

## 五、常见问题

**Q：reload 之后连接被断开？**

`keepalive` 没配或者配得太小。worker 进程退出时会把空闲连接全断掉，客户端没做重连就会看到一批 502。

**Q：切换完成但监控还显示旧集群有流量？**

DNS 缓存。客户端 TTL 是 60 秒，加上部分 SDK 自己还缓存一层，最长会滞后 5 分钟。

**Q：脚本退出码 2 但日志里没有错误？**

那是主动回退，不是崩溃。看 `switch.py` 输出的 `p99_diff` 那一行。

---

## 附：本文档用的排版元素

上面所有内容都是一份普通的 Markdown 文件。这份查看器把它渲染成了现在这样——标题、表格、代码高亮、引用块、任务列表、分隔线、脚注[^1]，还能点左上角 `☰` 看大纲。

代码块支持 **C#、JavaScript、Python、Bash、PowerShell、SQL、JSON、YAML、CSS、HTML、Markdown** 等十几种语言的高亮。

```python
def check_rollback(metrics, baseline, threshold=0.15):
    """P99 差距超过阈值就返回 True，调用方负责退权重。"""
    diff = (metrics["p99"] - baseline["p99"]) / baseline["p99"]
    if diff > threshold:
        print(f"P99 上涨 {diff:.1%}，超过阈值 {threshold:.0%}，建议回退")
        return True
    return False
```

一些行内样式：**加粗**、*斜体*、~~删除线~~，还有行内代码 `sudo systemctl restart nginx`。

任务清单长这样：

- [x] 配置校验通过
- [x] 证书还有 47 天
- [ ] 等第四批全量
- [ ] 窗口结束之后解除静默

[^1]: 脚注长这样。点这里的序号可以跳回正文，正文里的序号也可以跳下来。
