//the file list as a spreadsheet, mirroring CsvExport.cs: one row per book, the grid's columns after
//its name and path. RFC 4180 quoting; written with a BOM so Excel reads accented names right
(function (root) {
    "use strict";

    //quoted only when it has to be: a comma, a quote, a line break, or space at either end
    function quote(value) {
        const needs = /[,"\r\n]/.test(value) || (value.length > 0 && (/^\s/.test(value) || /\s$/.test(value)));
        return needs ? '"' + value.replace(/"/g, '""') + '"' : value;
    }

    //files: [{ name, path, getValue(tag) }]; columns: [{ tag, label }]
    function build(files, columns) {
        const rows = [["File", "Path", ...columns.map((c) => c.label)]];
        for (const f of files)
            rows.push([f.name, f.path, ...columns.map((c) => f.getValue(c.tag))]);
        return rows.map((r) => r.map(quote).join(",") + "\r\n").join("");
    }

    root.LiteCsv = { build, quote };
})(typeof window !== "undefined" ? window : globalThis);
