// 南京市全部公交线路（OpenStreetMap 的 route=bus 关系）以及它们的站点节点。
// 用法：curl -X POST --data-urlencode "data@nanjing-bus.overpassql" https://overpass-api.de/api/interpreter -o nanjing-bus.json
[out:json][timeout:300];
area["name"="南京市"]["boundary"="administrative"]->.city;
relation["type"="route"]["route"="bus"](area.city)->.routes;
.routes out body;
node(r.routes);
out body;
