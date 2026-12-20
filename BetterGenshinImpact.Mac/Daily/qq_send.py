"""通过现有 QQ 官方机器人发一条单聊。仅从标准输入接收已脱敏的摘要。"""
import hashlib
import datetime as dt
import json
import os
import re
import sys
from pathlib import Path

import requests
import yaml

ROOT = Path.home()/'Library/Application Support/BetterGI-Daily'
CONFIG = ROOT/'push.yml'
PIN = ROOT/'qq-recipient.sha256'
TOKEN_URL = 'https://bots.qq.com/app/getAppAccessToken'
API = 'https://api.sgroup.qq.com/v2/users/'

def read_account(file):
    values = yaml.safe_load(file.read_text(encoding='utf-8'))
    app, secret, target = (str(values['qq_bot_' + name]).strip()
                           for name in ('app_id', 'client_secret', 'openid'))
    if not app or not secret or not re.fullmatch(r'[a-zA-Z0-9_-]+', target):
        raise ValueError('config')
    return app, secret, target

def config(file, pin):
    app, secret, target = read_account(file)
    digest = hashlib.sha256((app+'\0'+target).encode()).hexdigest()
    if digest != pin.read_text().strip():
        raise ValueError('recipient changed')
    return app, secret, target

def send(post, keys, text):
    app, secret, target = keys
    # 取令牌可重试。消息一旦提交，即使超时也不重复发送。
    for attempt in range(2):
        try:
            r=post(TOKEN_URL,json={'appId':app,'clientSecret':secret},
                   timeout=(4,6),allow_redirects=False)
            if r.status_code >= 500 and not attempt:
                continue
            body=r.json()
            if r.status_code!=200 or body.get('code') not in (None,0,'0') or not body.get('access_token'):
                return 21
            token=body['access_token']
            break
        except (requests.RequestException,ValueError):
            if attempt: return 21
    try:
        r=post(API+target+'/messages',json={'msg_type':0,'content':text},
               headers={'Authorization':'QQBot '+token},timeout=(5,12),allow_redirects=False)
        result=r.json()
        if not 200<=r.status_code<300 or result.get('code') not in (None,0,'0'):
            return 22
        return 0 if result.get('id') else 23
    except Exception:
        return 23

def main():
    os.umask(0o077)
    try:
        if sys.argv[1:] == ['--pin-recipient']:
            app, _, target = read_account(CONFIG)
            with PIN.open('x') as pin:
                pin.write(hashlib.sha256((app+'\0'+target).encode()).hexdigest())
            PIN.chmod(0o600)
            # 从确认收件人时开始记录预检失败，不补发旧账户记录。
            marker = ROOT/'worker/logs/recovery/enabled.json'
            marker.parent.mkdir(parents=True, exist_ok=True)
            marker.write_text(json.dumps({'since':dt.datetime.now().strftime('%Y%m%d-%H%M%S')}))
            return 0
        if sys.argv[1:]:return 20
        text=sys.stdin.read(1201)
        if not text.startswith('【原神') or len(text)>1200:
            return 20
        keys=config(CONFIG,PIN)
        with requests.Session() as session:
            session.trust_env=False
            return send(session.post, keys, text)
    except Exception:
        # 不将网络异常、路径参数、令牌或响应体写到日志。
        return 20

if __name__=='__main__':
    sys.exit(main())
