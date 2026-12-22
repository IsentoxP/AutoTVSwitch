// Worker: PNG compression next to the rendering
onmessage = async ({ data: { image, name } }) => {
  try {
    const c = new OffscreenCanvas(image.width, image.height); c.getContext('2d', { alpha: false }).drawImage(image, 0, 0); image.close();
    const r = await fetch(`/out/${name}`, { method: 'POST', body: await c.convertToBlob({ type: 'image/png' }) });
    postMessage(r.ok ? null : `saving ${name}: ${r.status}`);
  } catch (e) { postMessage(String(e)); }
};
