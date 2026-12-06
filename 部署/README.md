# 下载服务（阿里云 ECS）

官网的安装包国内直链走这台机器，不经过 GitHub，也不用挂代理。

- 地址：<http://47.97.47.207:8080/>
- 服务器：阿里云 ECS 华东1（杭州），Ubuntu 24.04，2核2G
- 端口：8080（安全组 `sg-20261206` 已放行；80/443 因备案未办理被云侧阻断，不要用）
- 目录：`/opt/stardew-dl/public`

## 结构

```
/opt/stardew-dl/
├── nginx.conf          # 独立实例的配置，不碰宝塔那套
├── public/
│   ├── index.html                     # 落地页
│   ├── latest.json                    # 版本清单（客户端可用来查更新）
│   └── StardewSaveConverter-*.zip     # 安装包本体
└── logs/
```

## 为什么单独起一个 nginx

服务器上已经装了宝塔（自带 nginx 占着 80/888）。这里用宝塔的 nginx 二进制、但挂一份**独立配置**跑第二个实例，只监听 8080，改配置不会影响宝塔里已有的站点。

宝塔版 nginx 带 `ngx_lua`，独立配置里必须写 `lua_package_path`，否则启动报 `resty.core` 缺失。

## 服务管理

```bash
systemctl status stardew-dl     # 查看
systemctl restart stardew-dl    # 重启
nginx -t -c /opt/stardew-dl/nginx.conf -p /opt/stardew-dl/   # 检查配置
```

## 发新版时怎么换包

1. 把新 zip 放到 `/opt/stardew-dl/public/`
2. 改 `latest.json` 里的 `version` / `size` / `sha256` / `download`
3. 官网 `index.html` 里的下载链接指向新文件名
4. 宝塔防火墙（ufw）已放行 8080，无需再改

## 防火墙

- 云侧：安全组入方向 `TCP 8080/8080`，来源 `0.0.0.0/0`
- 本机：`ufw allow 8080/tcp`

两处缺一个，外网都连不上——排查时先 `ss -lntp | grep 8080` 确认服务在听，再从外部 `curl` 测。
