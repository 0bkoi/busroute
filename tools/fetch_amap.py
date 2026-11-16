#!/usr/bin/env python3
"""从高德开放平台下载南京公交线路，整理成本项目的线路文件 data/nanjing-amap.json。

这是一次性的数据准备脚本，不是系统的一部分。运行前把高德“Web服务”类型的 key
存到 .secret/amap.web.key（该目录不进仓库），然后在仓库根目录执行：

    python3 tools/fetch_amap.py

每个关键字的原始响应缓存在 data/amap-cache/，中断后重新运行会接着下载。
"""

import json
import math
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
KEY_FILE = ROOT / ".secret" / "amap.web.key"
CACHE_DIR = ROOT / "data" / "amap-cache"
OUTPUT = ROOT / "data" / "nanjing-amap.json"

API = "https://restapi.amap.com/v3/bus/linename"
CITY = "南京"
CITY_CODE = "025"

# 两次请求之间的间隔（秒）。个人开发者的 key 每秒只允许几次请求。
PAUSE = 0.4


def keywords():
    """生成要查询的线路名：1路到999路，以及 D、Y、G 开头的线路。"""
    words = [f"{n}路" for n in range(1, 1000)]
    words += [f"D{n}路" for n in range(1, 61)]
    words += [f"Y{n}路" for n in range(1, 41)]
    words += [f"G{n}路" for n in range(1, 13)]
    return words


def fetch(keyword, key):
    """查询一个线路名，返回接口的 JSON；结果缓存在文件里，已缓存的不再请求。"""
    cache = CACHE_DIR / (keyword + ".json")
    if cache.exists():
        return json.loads(cache.read_text(encoding="utf-8"))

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


def format_time(text):
    """把 "0530" 变成 "05:30"；空的或格式不对的返回 None。"""
    if isinstance(text, str) and len(text) == 4 and text.isdigit():
        return text[:2] + ":" + text[2:]
    return None


def convert(busline):
    """把接口返回的一条线路整理成线路文件里的一项；数据不完整时返回 None。"""
    stops = busline.get("busstops") or []
    if len(stops) < 2:
        return None

    coordinates = [parse_point(s["location"]) for s in stops]
    line = {
        "name": busline["name"],
        "stops": [
            {"name": s["name"], "lat": c[1], "lon": c[0]} for s, c in zip(stops, coordinates)
        ],
        "metersToNext": meters_between_stops(coordinates, busline.get("polyline") or ""),
    }

    first = format_time(busline.get("start_time"))
    last = format_time(busline.get("end_time"))
    if first and last:
        line["firstBus"] = first
        line["lastBus"] = last
    return line


def main():
    key = KEY_FILE.read_text(encoding="utf-8").strip()
    CACHE_DIR.mkdir(parents=True, exist_ok=True)

    lines = {}
    words = keywords()
    for number, keyword in enumerate(words, 1):
        try:
            data = fetch(keyword, key)
        except RuntimeError as error:
            print(f"在 {keyword} 停止：{error}", file=sys.stderr)
            break

        for busline in data.get("buslines") or []:
            # 接口是模糊匹配，查 "1路" 也会返回 "11路"，只留名字完全对上的南京线路。
            if busline.get("citycode") != CITY_CODE or not busline["name"].startswith(keyword + "("):
                continue
            if busline.get("status") != "1" or busline["id"] in lines:
                continue
            line = convert(busline)
            if line:
                lines[busline["id"]] = line

        if number % 50 == 0:
            print(f"{number}/{len(words)} 个关键字，已得到 {len(lines)} 条线路", flush=True)

    output = {
        "source": "高德开放平台公交线路查询",
        "coordinates": "GCJ-02",
        "lines": list(lines.values()),
    }
    OUTPUT.write_text(json.dumps(output, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"完成：{len(lines)} 条线路，已写入 {OUTPUT}")


if __name__ == "__main__":
    main()
