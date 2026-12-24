# 资源缺口记录

本地服务读取完整采集对象映射；固定主包、主题、资源表、配置包和地图包在启动时校验。
运行时未映射的请求返回 404，写入程序目录 `Data/missing-resources.jsonl`。
本次没有启动客户端，尚无由本地服务实际游玩生成的缺口清单。

## 已有下载任务的历史失败

来源：`captures/downloads/download-20261122-204558-19dd0f537c804d10ac625fc2f1af697e.jsonl`。
以下为该次任务最后记录，不证明后续采集或共享缓存仍缺少同一资源。
全部地址均位于原资源站 `/h32/` 下，本地服务不自动重新访问原站。

| 相对路径（h32 后） | 当次原因 |
| --- | --- |
| 0/resource/image/public/zfbthlbnum.tmf | HTTP 404 |
| 0/resource/image/single/十一月活动—至尊の璇珑龙仙示意图.jpg | HTTP 404 |
| 0/resource/sound/2140-3.mp3 | 本地路径访问被拒绝 |
| 1402/resource/cfg/config.json | 超过采集器 64 MB 上限 |
| 515/map/map20084/image/0_1.jpg | 本地路径访问被拒绝 |
| 515/map/map20084/image/0_0.jpg | 本地路径访问被拒绝 |
| 998/res/mount/mount10086_7r.png | 本地路径访问被拒绝 |
| 0/res/wing/wing30426_0_4d.png | 本地路径访问被拒绝 |

固定客户端使用已存在的 `config.cfg` 与已解码配置目录；
不能仅凭大体积 `config.json` 下载失败判定客户端配置包缺失。
两个 map20084 切片也不能当作首地图 map10076 的缺口。
首阶段实际缺口以本地运行请求及固定对象校验结果为准，不宣称 2.5 GB 资源已覆盖全部玩法。
