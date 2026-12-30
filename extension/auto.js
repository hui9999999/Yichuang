chrome.storage.local.get(['lang','style']).then(({lang='简体中文',style})=>globalThis.yichuangReader?.({mode:'both',lang,style}));
