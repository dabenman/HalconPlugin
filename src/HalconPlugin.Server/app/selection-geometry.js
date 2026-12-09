"use strict";
window.SelectionGeometry = {
    clone(value) { return structuredClone(value); },
    local(g, point) {
        const x = point.column - g.column, y = point.row - g.row;
        return { x: x * Math.cos(g.angle) - y * Math.sin(g.angle), y: x * Math.sin(g.angle) + y * Math.cos(g.angle) };
    },
    world(g, x, y) {
        return { column: g.column + x * Math.cos(g.angle) + y * Math.sin(g.angle),
            row: g.row - x * Math.sin(g.angle) + y * Math.cos(g.angle) };
    },
    move(g, delta) {
        const result = this.clone(g);
        result.row += delta.row; result.column += delta.column;
        if (result.points) result.points = result.points.map(p => ({ row: p.row + delta.row, column: p.column + delta.column }));
        return result;
    },
    resize(g, handle, point) {
        const local = this.local(g, point), [sx, sy] = handle;
        const anchorX = -sx * g.half_width, anchorY = -sy * g.half_height;
        const x = sx === 0 ? 0 : (anchorX + local.x) / 2;
        const y = sy === 0 ? 0 : (anchorY + local.y) / 2;
        const center = this.world(g, x, y);
        return { ...g, ...center, half_width: sx === 0 ? g.half_width : Math.max(.5, Math.abs(local.x - anchorX) / 2),
            half_height: sy === 0 ? g.half_height : Math.max(.5, Math.abs(local.y - anchorY) / 2) };
    },
    rotate(g, start, current) {
        const angle = g.angle + Math.atan2(-(current.row - g.row), current.column - g.column) -
            Math.atan2(-(start.row - g.row), start.column - g.column);
        return { ...g, angle: Math.atan2(Math.sin(angle), Math.cos(angle)), shape: "rotated_rectangle" };
    }
};
