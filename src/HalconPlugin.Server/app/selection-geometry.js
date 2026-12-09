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
    },
    clampToImage(g, width, height) {
        if (!g || !width || !height) return g;
        const maxX = width - 1, maxY = height - 1;
        const r = this.clone(g);
        if (r.shape === "point") {
            r.column = Math.max(0, Math.min(maxX, r.column));
            r.row = Math.max(0, Math.min(maxY, r.row));
            return r;
        }
        if ((r.shape === "line" || r.shape === "polygon") && Array.isArray(r.points) && r.points.length) {
            r.points = r.points.map(p => ({
                row: Math.max(0, Math.min(maxY, p.row)),
                column: Math.max(0, Math.min(maxX, p.column))
            }));
            const rows = r.points.map(p => p.row), cols = r.points.map(p => p.column);
            r.row = (Math.min(...rows) + Math.max(...rows)) / 2;
            r.column = (Math.min(...cols) + Math.max(...cols)) / 2;
            r.half_height = Math.max(0.5, (Math.max(...rows) - Math.min(...rows)) / 2);
            r.half_width = Math.max(0.5, (Math.max(...cols) - Math.min(...cols)) / 2);
            return r;
        }
        if (r.shape === "rectangle" || Math.abs(r.angle || 0) < 1e-9) {
            const left = Math.max(0, Math.min(maxX - 1, r.column - r.half_width));
            const right = Math.max(left + 1, Math.min(maxX, r.column + r.half_width));
            const top = Math.max(0, Math.min(maxY - 1, r.row - r.half_height));
            const bottom = Math.max(top + 1, Math.min(maxY, r.row + r.half_height));
            r.column = (left + right) / 2;
            r.row = (top + bottom) / 2;
            r.half_width = Math.max(0.5, (right - left) / 2);
            r.half_height = Math.max(0.5, (bottom - top) / 2);
            return r;
        }
        const c = Math.abs(Math.cos(r.angle)), s = Math.abs(Math.sin(r.angle));
        let extX = r.half_width * c + r.half_height * s;
        let extY = r.half_width * s + r.half_height * c;
        if (extX * 2 > maxX || extY * 2 > maxY) {
            const k = Math.min(maxX / Math.max(1e-6, extX * 2), maxY / Math.max(1e-6, extY * 2));
            r.half_width = Math.max(0.5, r.half_width * k);
            r.half_height = Math.max(0.5, r.half_height * k);
            extX = r.half_width * c + r.half_height * s;
            extY = r.half_width * s + r.half_height * c;
        }
        r.column = Math.max(extX, Math.min(maxX - extX, r.column));
        r.row = Math.max(extY, Math.min(maxY - extY, r.row));
        return r;
    }
};
