"""通过现有 QQ 官方机器人发送单聊日报和配图。仅从标准输入接收已脱敏的摘要。"""
import hashlib
import base64
import datetime
import json
import os
import re
import sys
from pathlib import Path

import requests
import yaml

HERE = Path(__file__).resolve().parent
ROOT = Path.home()/'Library/Application Support/BetterGI-Daily'
CONFIG = ROOT/'push.yml'
PIN = ROOT/'qq-recipient.sha256'
TOKEN_URL = 'https://bots.qq.com/app/getAppAccessToken'
API = 'https://api.sgroup.qq.com/v2/users/'

RECEIPTS = ROOT/'qq-receipts'

def receipt(response, result, code, *, mode="text", upload=None):
    """只保存本机排查所需的回执字段。受理不表示设备展示，回执写入失败也不重发。"""
    now=datetime.datetime.now().astimezone()
    record={'at':now.isoformat(timespec='seconds'),'result':code}
    if mode!='text':record['mode']=mode
    if upload is not None:record['upload']=upload
    slot=os.environ.get('BGI_CLIENT_RUN','')
    if re.fullmatch(r'[0-9]{8}-[0-9]{4}(?:[0-9]{2}-manual)?',slot):
        record['slot']=slot
    if response is not None:
        record['http']=response.status_code
        trace=response.headers.get('X-Tps-trace-id') or response.headers.get('X-Request-ID')
        if isinstance(trace,str) and re.fullmatch(r'[\w.:/-]{1,160}',trace):
            record['trace']=trace
    if isinstance(result,dict):
        if re.fullmatch(r'-?[0-9]{1,12}',str(result.get('code'))):
            record['api_code']=int(result['code'])
        mid=result.get('id')
        if code==0 and isinstance(mid,(str,int)) and 0<len(str(mid))<=512:
            record['message_id']=str(mid)
    RECEIPTS.mkdir(mode=0o700,parents=True,exist_ok=True)
    name=now.strftime('%Y%m%d-%H%M%S-%f')+'.json'
    fd=os.open(RECEIPTS/name,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
    with os.fdopen(fd,'w',encoding='utf-8') as out:
        json.dump(record,out,ensure_ascii=False)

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

def upload_image(post, target, headers, picture):
    """直传到同一 QQ 收件人的媒体接口。仅上传，不触发发送，不依赖公网图床。"""
    try:
        response=post(API+target+'/files',json=dict(file_type=1,srv_send_msg=False,
              file_data=base64.b64encode(picture).decode("ascii")),headers=headers,
              timeout=(4,10),allow_redirects=False)
        data=response.json()
        info=data.get('file_info')
        if 200<=response.status_code<300 and data.get('code') in (None,0,'0') and isinstance(info,str) and info.strip():
            return info,'ok'
        code=str(data.get('code',''))
        return None,'api-'+code if re.fullmatch(r'-?[0-9]{1,12}',code) else 'http-'+str(response.status_code)
    except Exception:
        return None,'unconfirmed'

def submit(post,target,headers,payload,record,mode):
    """提交一次，只有平台明确返回消息 ID 才继续。"""
    r=result=None
    code=23
    try:
        r=post(API+target+'/messages',json=payload,headers=headers,
               timeout=(5,12),allow_redirects=False)
        result=r.json()
        if not 200<=r.status_code<300 or result.get('code') not in (None,0,'0'):
            code=22
        elif isinstance(result.get('id'),(str,int)) and not isinstance(result['id'],bool) and result['id'] and str(result['id']).strip():
            code=0
    except Exception:
        code=23
    if record is not None:
        try:
            if mode=='text':record(r,result,code)
            else:record(r,result,code,mode=mode,upload='ok' if mode=='media' else None)
        except Exception:pass
    return code

def send(post, keys, text, *, record=None, picture=None, markdown=None):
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
    headers={'Authorization':'QQBot '+token}
    # QQ 的图片说明不能渲染标题。先发原生 Markdown，受理后只附图一次。
    if markdown:
        payload={'msg_type':2,'markdown':{'content':markdown}}
        mode='markdown'
    else:
        payload={'msg_type':0,'content':text}
        mode='text'
    code=submit(post,target,headers,payload,record,mode)
    if code or not picture:return code
    info,upload=upload_image(post,target,headers,picture)
    if info:
        submit(post,target,headers,{'msg_type':7,'content':' ','media':{'file_info':info}},record,'media')
    elif record is not None:
        try:record(None,None,22,mode='media',upload=upload)
        except Exception:pass
    # 附图有独立回执，失败不触发已送达文字的补发或游戏重跑。
    return 0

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
            marker.write_text(json.dumps({'since':datetime.datetime.now().strftime('%Y%m%d-%H%M%S')}))
            return 0
        if sys.argv[1:] not in ([], ['--report']):return 20
        picture=markdown=None
        if sys.argv[1:]==['--report']:
            body=json.loads(sys.stdin.read(6*1024*1024))
            text=body['caption']
            markdown=body['markdown']
            if not markdown.startswith('## 原神') or len(markdown)>1200:return 20
            if body.get('picture') is not None:
                picture=base64.b64decode(body['picture'],validate=True)
                if not (picture.startswith(b'\xff\xd8') and picture.endswith(b'\xff\xd9') and len(picture)<=4*1024*1024):
                    return 20
        else:
            text=sys.stdin.read(1201)
        if not text.startswith('【原神') or len(text)>1200:
            return 20
        if text.startswith('【原神定时异常】'):
            # 兼容客户端的隔离模式入口。只取固定的预检提示。
            sys.path.insert(0,str(HERE))
            from report_templates import Notice
            form=Notice()
            form.add('blocked',reason=text.split('】',1)[1][:90])
            text=form.render('blocked',datetime.datetime.now().strftime('%m月%d日 %H:%M'))
        if not markdown:
            # 客户端启动受阻、专项复测和降级通知同样区分标题和正文。
            title,sep,details=text.partition('】')
            if sep:markdown='## '+title[1:]+'\n\n'+details.lstrip()
        keys=config(CONFIG,PIN)
        with requests.Session() as session:
            session.trust_env=False
            return send(session.post, keys, text, record=receipt, picture=picture, markdown=markdown)
    except Exception:
        # 不将网络异常、路径参数、令牌或响应体写到日志。
        return 20

if __name__=='__main__':
    sys.exit(main())
