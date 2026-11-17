#!/usr/bin/env python3
"""从高德开放平台下载南京公交线路，整理成本项目的线路文件 data/nanjing-amap.json。

这是一次性的数据准备脚本，不是系统的一部分。运行前把高德“Web服务”类型的 key
存到 .secret/amap.web.key（该目录不进仓库），然后在仓库根目录执行：

    python3 tools/fetch_amap.py

每个关键字的原始响应缓存在 data/amap-cache/，中断后重新运行会接着下载；
加 --offline 则不联网，只用缓存重新生成文件。
"""

import json
import math
import os
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
# 默认读 .secret/amap.web.key；想换一个 key 文件时设置环境变量 AMAP_KEY_FILE。
KEY_FILE = Path(os.environ.get("AMAP_KEY_FILE", ROOT / ".secret" / "amap.web.key"))
CACHE_DIR = ROOT / "data" / "amap-cache"
OUTPUT = ROOT / "data" / "nanjing-amap.json"

API = "https://restapi.amap.com/v3/bus/linename"
CITY = "南京"
CITY_CODE = "025"

# 两次请求之间的间隔（秒）。个人开发者的 key 每秒只允许几次请求。
PAUSE = 0.4


def base_name(line_name):
    """去掉线路名里括号中的起终点和斜杠后的别名："325路(甲--乙)" 变成 "325路"。"""
    return re.split(r"[(（/]", line_name)[0]


def keywords():
    """生成要查询的线路名，按优先级排序，配额不够时先拿到最有用的。

    1路到199路是主城区线路；300 多路在栖霞、仙林；200 多路是主城的微循环线；
    D 开头是大站快车，Y 开头是夜间线，G 开头是观光线；500 多路在江北，700 多路在江宁。
    """
    words = [f"{n}路" for n in range(1, 200)]
    words += [f"{n}路" for n in range(300, 400)]
    words += [f"{n}路" for n in range(200, 300)]
    for prefix, last in (("D", 70), ("Y", 42), ("G", 20)):
        words += [f"{prefix}{n}路" for n in range(1, last + 1)]
    words += [f"{n}路" for n in range(500, 600)]
    words += [f"{n}路" for n in range(700, 800)]

    # OpenStreetMap 数据里出现过的线路编号确定存在，排在盲目枚举之前。
    osm_file = ROOT / "data" / "nanjing-bus.json"
    if osm_file.exists():
        elements = json.loads(osm_file.read_text(encoding="utf-8"))["elements"]
        refs = sorted({e["tags"]["ref"].strip() for e in elements if e["type"] == "relation" and e.get("tags", {}).get("ref")})
        words += [r if r.endswith(("路", "线")) else r + "路" for r in refs]

    words += [f"B{n}路" for n in range(1, 41)]
    # B 线里编号不连续的几条：就医专线和江北、江宁的接驳线。
    words += ["B61路", "B90路", "B600路"] + [f"B{n}路" for n in range(800, 806)]
    words += [f"{n}路" for n in range(400, 1000)]

    # 去掉重复的，保持顺序。
    return list(dict.fromkeys(words))


def cached(keyword):
    """读取某个关键字已缓存的响应；没有缓存时返回 None。"""
    cache = CACHE_DIR / (keyword + ".json")
    if cache.exists():
        return json.loads(cache.read_text(encoding="utf-8"))
    return None


def fetch(keyword, key):
    """查询一个线路名，返回接口的 JSON；结果缓存在文件里，已缓存的不再请求。"""
    cache = CACHE_DIR / (keyword + ".json")
    data = cached(keyword)
    if data is not None:
        return data

    query = urllib.parse.urlencode(
        {"city": CITY, "keywords": keyword, "extensions": "all", "offset": 20, "key": key}
    )
    for attempt in range(5):
        with urllib.request.urlopen(API + "?" + query, timeout=20) as response:
            data = json.loads(response.read().decode("utf-8"))

        if data.get("status") == "1":
            cache.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
            time.sleep(PAUSE)
            return data

        # 每秒请求数超限：等一会儿再试。其他错误（例如当天配额用完）直接停止。
        if "QPS" in data.get("info", ""):
            time.sleep(2 + attempt * 2)
            continue

        raise RuntimeError(f"高德接口返回错误：{data.get('info')}（{data.get('infocode')}）")

    raise RuntimeError("连续多次超过每秒请求数限制。")


def distance_m(a, b):
    """两个 (经度, 纬度) 点之间的直线距离，单位米。"""
    lon1, lat1, lon2, lat2 = map(math.radians, (a[0], a[1], b[0], b[1]))
    h = math.sin((lat2 - lat1) / 2) ** 2 + math.cos(lat1) * math.cos(lat2) * math.sin((lon2 - lon1) / 2) ** 2
    return 6371000 * 2 * math.asin(math.sqrt(h))


def parse_point(text):
    """把 "118.94,32.11" 解析成 (经度, 纬度)。"""
    lon, lat = text.split(",")
    return float(lon), float(lat)


def meters_between_stops(stops, polyline):
    """沿着线路的折线计算相邻两站之间的路程（米）。

    折线是线路沿道路走过的一串点。先把每个站对应到折线上离它最近的点
    （只往前找，保证顺序），再用折线的累计长度相减。
    """
    points = [parse_point(p) for p in polyline.split(";") if p]
    cumulative = [0.0]
    for i in range(1, len(points)):
        cumulative.append(cumulative[-1] + distance_m(points[i - 1], points[i]))

    indexes = []
    start = 0
    for stop in stops:
        best = min(range(start, len(points)), key=lambda i: distance_m(points[i], stop), default=start)
        indexes.append(best)
        start = best

    result = []
    for i in range(len(stops) - 1):
        meters = cumulative[indexes[i + 1]] - cumulative[indexes[i]] if points else 0
        if meters <= 0:
            # 折线对不上时退回到直线距离乘绕路系数。
            meters = distance_m(stops[i], stops[i + 1]) * 1.3
        result.append(round(meters))
    return result


def simplify(points, tolerance_m):
    """抽稀折线：去掉几乎在一条直线上的点，形状的偏差不超过 tolerance_m 米。

    用的是 Douglas-Peucker 算法：先只保留首尾两点；找出离“首尾连线”最远的点，
    如果它离得比容许的偏差远，就保留它，并对它左右两半各自重复这个过程。
    """
    if len(points) < 3:
        return points

    # 先把经纬度换成以米为单位的平面坐标，才能直接算距离。
    k = math.cos(math.radians(points[0][1]))
    flat = [(lon * 111320 * k, lat * 110540) for lon, lat in points]

    keep = [False] * len(points)
    keep[0] = keep[-1] = True
    todo = [(0, len(points) - 1)]
    while todo:
        first, last = todo.pop()
        ax, ay = flat[first]
        bx, by = flat[last]
        dx, dy = bx - ax, by - ay
        length = math.hypot(dx, dy)

        farthest, farthest_distance = -1, tolerance_m
        for i in range(first + 1, last):
            px, py = flat[i]
            if length == 0:
                distance = math.hypot(px - ax, py - ay)
            else:
                # 点到直线的距离 = 叉积的绝对值 / 底边长度。
                distance = abs(dx * (py - ay) - dy * (px - ax)) / length
            if distance > farthest_distance:
                farthest, farthest_distance = i, distance

        if farthest >= 0:
            keep[farthest] = True
            todo.append((first, farthest))
            todo.append((farthest, last))

    return [point for point, kept in zip(points, keep) if kept]


def format_time(text):
    """把 "0530" 变成 "05:30"；空的或格式不对的返回 None。"""
    if isinstance(text, str) and len(text) == 4 and text.isdigit():
        return text[:2] + ":" + text[2:]
    return None


def is_metro(busline):
    """是不是地铁（高德把地铁和市域快线的类型写成“地铁”）。"""
    kind = busline.get("type")
    return isinstance(kind, str) and ("地铁" in kind or "轨道" in kind)


def convert(busline):
    """把接口返回的一条线路整理成线路文件里的一项；数据不完整时返回 None。

    地铁线路加上 "mode": "metro" 和官方颜色；地铁站名后面加“(地铁站)”，
    这样不会和同名的公交站合并成一个站（地铁和公交之间靠步行换乘）。
    """
    stops = busline.get("busstops") or []
    if len(stops) < 2:
        return None

    metro = is_metro(busline)
    suffix = "(地铁站)" if metro else ""
    coordinates = [parse_point(s["location"]) for s in stops]
    line = {"name": busline["name"]}
    if metro:
        line["mode"] = "metro"
        color = busline.get("uicolor")
        if isinstance(color, str) and re.fullmatch(r"[0-9A-Fa-f]{6}", color):
            line["color"] = "#" + color.upper()
    line["stops"] = [
        {"name": s["name"] + suffix, "lat": c[1], "lon": c[0]} for s, c in zip(stops, coordinates)
    ]
    line["metersToNext"] = meters_between_stops(coordinates, busline.get("polyline") or "")

    # 线路沿道路走过的形状，只用来画图。原始折线每条线路有几百个点，抽稀到偏差不超过 5 米。
    polyline = [parse_point(p) for p in (busline.get("polyline") or "").split(";") if p]
    if len(polyline) >= 2:
        line["path"] = [[round(lon, 5), round(lat, 5)] for lon, lat in simplify(polyline, 5)]

    first = format_time(busline.get("start_time"))
    last = format_time(busline.get("end_time"))
    if first and last:
        line["firstBus"] = first
        line["lastBus"] = last
    return line


def collect(data, lines):
    """把一次响应里的南京公交和地铁线路都收进 lines（按线路编号去重）。

    接口是模糊匹配：查 "20路" 还会返回 "20路区间"、"B20路"、"D20路" 等。
    这些也都是真实线路，全部保留，一次请求就能多拿几条。
    只收正在运营的（status 为 1），在建、未开通的地铁线路不要。
    """
    for busline in data.get("buslines") or []:
        if busline.get("citycode") != CITY_CODE or busline.get("status") != "1":
            continue
        if busline["id"] not in lines:
            line = convert(busline)
            if line:
                lines[busline["id"]] = line


def main():
    CACHE_DIR.mkdir(parents=True, exist_ok=True)

    # 第一步：把已缓存的响应全部读进来，不花任何请求。
    lines = {}
    # 地铁线路的响应在 metro 子目录里（按“地铁1号线”这样的关键字查的）。
    for cache in sorted(CACHE_DIR.glob("*.json")) + sorted(CACHE_DIR.glob("metro/*.json")):
        collect(json.loads(cache.read_text(encoding="utf-8")), lines)
    print(f"缓存里已有 {len(lines)} 条线路", flush=True)

    # 第二步：只请求“还没查过、而且还没拿到”的线路名，不浪费配额。
    # 加参数 --offline 时跳过这一步，只用缓存重新生成文件。
    if "--offline" not in sys.argv:
        key = KEY_FILE.read_text(encoding="utf-8").strip()
        requests = 0
        for keyword in keywords():
            known = {base_name(line["name"]) for line in lines.values()}
            if keyword in known or cached(keyword) is not None:
                continue
            try:
                collect(fetch(keyword, key), lines)
            except RuntimeError as error:
                print(f"在 {keyword} 停止：{error}", file=sys.stderr)
                break
            requests += 1
            if requests % 20 == 0:
                print(f"已请求 {requests} 次，共 {len(lines)} 条线路（刚查完 {keyword}）", flush=True)
        print(f"本次共请求 {requests} 次", flush=True)

    # 第三步：有些线路名字完全相同（同一条线路的不同班次），后面的加上序号。
    used = set()
    for line in lines.values():
        name = line["name"]
        number = 2
        while name in used:
            name = f"{line['name']}#{number}"
            number += 1
        used.add(name)
        line["name"] = name

    # 第四步：统一站名写法。不同公司录入的站名有的带间隔号有的不带
    # （"江东北路·定淮门大街" 和 "江东北路定淮门大街" 是同一个站），统一成出现次数多的那种。
    counts = {}
    for line in lines.values():
        for stop in line["stops"]:
            counts[stop["name"]] = counts.get(stop["name"], 0) + 1
    best = {}
    for name, count in counts.items():
        key = name.replace("·", "").replace(" ", "")
        if key not in best or count > counts[best[key]]:
            best[key] = name
    renamed = 0
    for line in lines.values():
        for stop in line["stops"]:
            preferred = best[stop["name"].replace("·", "").replace(" ", "")]
            if preferred != stop["name"]:
                stop["name"] = preferred
                renamed += 1
    print(f"统一了 {renamed} 处站名写法")

    # 每条线路写成一行：文件不会因为缩进变得很大，以后数据有变化时也能看出是哪条线路变了。
    rows = [json.dumps(line, ensure_ascii=False, separators=(",", ":")) for line in lines.values()]
    text = '{"source":"高德开放平台公交线路查询","coordinates":"GCJ-02","lines":[\n' + ",\n".join(rows) + "\n]}\n"
    OUTPUT.write_text(text, encoding="utf-8")
    print(f"完成：{len(lines)} 条线路，已写入 {OUTPUT}")


if __name__ == "__main__":
    main()
