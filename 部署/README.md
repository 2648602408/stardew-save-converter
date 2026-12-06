# 下载服务（阿里云 ECS）

**官网主下载已经不走这台机器了**：国内直连下载现在指向阿里云 OSS 的 https 直链
（`stardew-dl.oss-cn-hangzhou.aliyuncs.com`），点一下直接下，不用中转页。
这台 ECS 上的 8080 保留为**兜底入口**：OSS 欠费、被限流或异常时还能从这里拿包。

- 地址：<http://47.97.47.207:8080/>
- 服务器：阿里云 ECS 华东1（杭州），Ubuntu 24.04，2核2G
- 端口：8080（安全组 `sg-20261206` 已放行；80/443 因备案未办理被云侧阻断，不要用）
- 目录：`/opt/stardew-dl/public`

## 结构

```
/opt/stardew-dl/
├── nginx.conf          # 独立实例的配置，不碰宝塔那套
├── public/
│   ├── index.html                     # 落地页（仓库里的 部署/下载页/index.html 是它的源文件）
│   ├── latest.json                    # 版本清单（客户端可用来查更新）
│   └── StardewSaveConverter-*.zip     # 安装包本体
└── logs/
```

仓库里的对应关系：

```
部署/
├── nginx.conf          # → /opt/stardew-dl/nginx.conf
├── stardew-dl.service  # → /etc/systemd/system/stardew-dl.service
├── 下载页/index.html   # → /opt/stardew-dl/public/index.html
└── README.md
```

## 改落地页

改 `部署/下载页/index.html`，然后把它传上去就行（纯静态，不用重启服务）：

```bash
scp 部署/下载页/index.html root@47.97.47.207:/opt/stardew-dl/public/index.html
```

页面上有两个必须对齐的地方：下载按钮的文件名、`大小 / SHA-256` 这两行。换包时一处都不能漏。
「← 返回官网首页」指向 <https://2648602408.github.io/>，官网若换地址，这里也要同步。

## 官网发布（GitHub Pages）

官网只有一个线上地址：<https://2648602408.github.io/>，源文件是本仓库的 `官网/index.html`。
发布 = 把 `官网/index.html`（以及同目录的 `hero-farm.jpg` / `hero-app.png` / `app.ico`）推到
`2648602408/2648602408.github.io` 仓库的 `main`，GitHub Pages 会自动重建，约 30–60 秒生效。

- 这个 Pages 仓库只需要 4 个文件 + `.nojekyll`，没有构建步骤
- 曾经发布过的 doubao-html 版本（`app_17kde6t3rfs`）已停用，不再随仓库更新，只作应急备份
- 推完用 `curl https://2648602408.github.io/` 确认新内容出现，别只看推送成功

## 安装包上传 OSS

官网按钮直接指向 OSS 对象，所以换包时 OSS 那份必须同步，否则用户下到旧版：

1. 阿里云控制台 → 对象存储 OSS → bucket `stardew-dl`（华东1 杭州，公共读）
2. 「文件管理」→ 上传 `发布\StardewSaveConverter-<日期>.zip`（**是 zip，不是解压后的文件夹**）
3. 拿到的直链形如 `https://stardew-dl.oss-cn-hangzhou.aliyuncs.com/StardewSaveConverter-<日期>.zip`
4. 官网 `index.html` 里三处下载链接（导航、首屏、三步上手下方）都换成新地址
5. 本地核验：`curl -I` 应返回 `200` + `Content-Type: application/zip`，再比对 SHA-256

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

1. 上传新 zip 到 OSS bucket `stardew-dl`（见上节），拿到 https 直链
2. 把新 zip 同步放到 `/opt/stardew-dl/public/`（兜底用）
3. 改 `latest.json` 的 `version` / `size` / `sha256` / `download` / `fallback`，传上去
4. 改 `部署/下载页/index.html`（文件名、大小、SHA-256）并上传
5. 改 `官网/index.html` 的三处下载链接和包体大小，推到 Pages 仓库
6. 宝塔防火墙（ufw）已放行 8080，无需再改

## 防火墙

- 云侧：安全组入方向 `TCP 8080/8080`，来源 `0.0.0.0/0`
- 本机：`ufw allow 8080/tcp`

两处缺一个，外网都连不上——排查时先 `ss -lntp | grep 8080` 确认服务在听，再从外部 `curl` 测。
