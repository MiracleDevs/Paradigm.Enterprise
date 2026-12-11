#!/usr/bin/env node

// Dynamic imports work in repositories using either CommonJS or ES modules.
async function main() {
    const args = process.argv.slice(2);
    if (args.length === 1 && ['--help', '-h'].includes(args[0])) {
        console.log('Usage: node replace-ts-variables.js <client-directory> <code-generator-appsettings.json>');
        return;
    }
    if (args.length !== 2) {
        console.error('Usage: node replace-ts-variables.js <client-directory> <code-generator-appsettings.json>');
        process.exitCode = 2;
        return;
    }
    const fs = await import('node:fs/promises');
    const path = await import('node:path');
    const client = path.resolve(args[0]);
    const settings = JSON.parse(await fs.readFile(path.resolve(args[1]), 'utf8'));
    const output = settings.proxiesGenerator?.outputFile;
    if (typeof output !== 'string' || !output.trim() || path.isAbsolute(output) || /^[A-Za-z]:/.test(output)) {
        throw new Error('proxiesGenerator.outputFile must be a path relative to the code-generator project.');
    }
    const file = path.resolve(path.dirname(path.resolve(args[1])), output.replace(/\\/g, path.sep));
    const relative = path.relative(client, file);
    if (!relative || relative === '..' || relative.startsWith(`..${path.sep}`) || path.isAbsolute(relative) || path.extname(file) !== '.ts') {
        throw new Error('The proxy output must be a TypeScript file inside the client directory.');
    }
    const source = await fs.readFile(file, 'utf8');
    // Only property declarations with a trailing undefined union; leave variables and methods intact.
    const result = source.replace(/^([ \t]*)([A-Za-z_$][\w$]*)\??:[ \t]*([A-Za-z_$][\w$.<>,\[\] |?]*?)[ \t]*\|[ \t]*undefined[ \t]*;(?=[ \t]*\r?$)/gm,
        (_, indent, name, type) => `${indent}${name}?: ${type.trim()};`);
    if (result !== source) await fs.writeFile(file, result, 'utf8');
    console.log(`Processed ${file}`);
}

main().catch(error => {
    console.error(error.message);
    process.exitCode = 1;
});
