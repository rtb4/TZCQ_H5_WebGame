var uid = getUrlParam('username')
var server = getUrlParam('server')
var viplevel = getUrlParam('viplevel')
var client = getUrlParam('client')
var adult = getUrlParam('adult')
var time = getUrlParam('time')
var sign = getUrlParam('sign')

var windowurl = ''
var loginType
if (client == 0) {
  loginType = 1
} else if (client == 1 || client == 2) {
  loginType = 2
} else if (client == 3) {
  loginType = 3
}
var is_adult
if (adult == 1) {
  is_adult = 1
} else if (adult == 0) {
  is_adult = 2
} else {
  is_adult = 0
}
var urlenv =
  '&is_adult=' +
  is_adult +
  '&server_id=' +
  server +
  '&loginType=' +
  loginType +
  '&PcGame=true'

var price

try {
  if (
    self.location == top.location ||
    top.location.origin.indexOf('9377.com') == -1
  ) {
    top.location.href = 'http://www.9377.com/'
  }
} catch (e) {
  // 跨域场景忽略此检查
}

function ChannelLogin() {
  var def = $.Deferred()
  var res = {}
  // 激活上报
  juheSdkActive()
  res.data = {
    username: uid,
    server: server,
    viplevel: viplevel,
    client: client,
    adult: adult,
    time: time,
    sign: sign,
  }
  def.resolve(res)
  return def.promise() //就在这里调用
}
//支付
function ChannelPay(info) {
  var def = $.Deferred()
  let time = Math.floor(Date.now() / 1000)
  var res = '支付'
  var data = {
    gid: 7623,
    server: info.data.server_id,
    uname: getUrlParam('username'),
    size: '256',
    role: info.data.role_name,
    role_id: info.data.role_id,
    post: '1',
    money: info.data.amount,
    game_coin: info.data.amount * 1000,
    actor_name: info.data.order,
    time: time,
  }
  price = info.data.amount
  var payurl =
    'https://wvw.9377.com/pay/qrcode.php?gid=7623&server=' +
    data.server +
    '&uname=' +
    data.uname +
    '&size=256&role=' +
    data.role +
    '&role_id=' +
    data.role_id +
    '&post=1&money=' +
    data.money +
    '&game_coin=' +
    data.game_coin +
    '&actor_name=' +
    data.actor_name +
    '&time=' +
    data.time
  var iconUrl =
    '//s.9377.com/api/qrcode.php?code=' +
    encodeURIComponent(payurl) +
    '&size=256'
  // var myframe = document.getElementById("ARframe")
  // var pData = {
  //   payurl:iconUrl,// 二维码图片链接
  //   width:256, // 二维码宽
  //   height:256,// 二维码高
  // }
  // myframe.contentWindow.postMessage({data:pData,operation:'jhPay'},'*')
  showIframe(iconUrl, 200, 200)
  def.resolve(res)
  return def.promise() //就在这里调用
}
function showIframe(url, w, h) {
  //防止重复弹窗
  if ($('#YuFrame1Bg').length) return
  //添加iframe
  var if_w = w
  var if_h = h
  //allowTransparency='true' 设置背景透明
  $(
    "<div id='YuFrame1' name='YuFrame1' style='position:absolute;z-index:4;' ><img id='YuFrame2'></div>",
  ).prependTo('body')
  $(
    `<div id='YuFrameText1' name='YuFrameText1' style='position:absolute;z-index:4;text-align:center;width:250px;left:calc(50% - 125px);color:#f8bc53;font-size:20px;font-weight:700;' >￥${price}</div>`,
  ).prependTo('body')
  $(
    `<div id='YuFrameText2' name='YuFrameText2' style='position:absolute;z-index:4;text-align:center;width:400px;left:calc(50% - 200px);color:#f8bc53;font-size:18px;' >使用支付宝或微信扫一扫，请勿重复扫码</div>`,
  ).prependTo('body')
  $('#YuFrame1').css('width', if_w)
  $('#YuFrame1').css('height', if_h)

  var st = document.documentElement.scrollTop || document.body.scrollTop //滚动条距顶部的距离
  var sl = document.documentElement.scrollLeft || document.body.scrollLeft //滚动条距左边的距离
  var ch = document.documentElement.clientHeight //屏幕的高度
  var cw = document.documentElement.clientWidth //屏幕的宽度
  var objH = $('#YuFrame1').height() //浮动对象的高度
  var objW = $('#YuFrame1').width() //浮动对象的宽度
  var objT = Number(st) + (Number(ch) - Number(objH)) / 2
  var objL = Number(sl) + (Number(cw) - Number(objW)) / 2
  $('#YuFrame1').css('left', objL)
  $('#YuFrame1').css('top', objT)
  $('#YuFrame2').attr('src', url)
  $('#YuFrame2').css('width', w)
  $('#YuFrameText1').css('top', objT - 30)
  $('#YuFrameText2').css('top', objT + 10 + 200)

  //添加背景遮罩
  $(
    "<div id='YuFrame1Bg' style='width:350px;height:350px;border-radius: 4px;border: 1px solid #eba811;background-color: #140F0C;display:block;z-index:3;position:absolute;left:calc(50% - 175px);top:calc(50% - 175px);filter:Alpha(Opacity=30);/* IE */-moz-opacity:0.4;/* Moz + FF */'><img class='class' src='https://juhe-h5.dev.shengaowl.com/9377/03/close.png' style='position: absolute;left: 50%; top: calc(50% - 20px); margin-left: 120px; margin-top: -145px; width: 40px; height: 40px;cursor: pointer;z-index:9;' /></div>",
  ).prependTo('body')
  // var bgWidth = Math.max($("body").width(),cw);
  // var bgHeight = Math.max($("body").height(),ch);
  // $("#YuFrame1Bg").css({width:bgWidth,height:bgHeight});

  //点击背景遮罩移除iframe和背景
  $('#YuFrame1Bg').click(function () {
    $('#YuFrame1').remove()
    $('#YuFrame1Bg').remove()
    $('#YuFrameText1').remove()
    $('#YuFrameText2').remove()
  })
}
//上报信息
function ChannelRole(info) {
  var def = $.Deferred()
  let time = new Date().getTime()
  if (info.type == 'create') {
    let params = {
      m: 'game',
      cc: 'reportRole',
      a: 'webPush',
      report_type: 'createrole',
      username: uid,
      game_id: 7623,
      server_id: info.server_id,
      server_name: info.server_name,
      role_id: info.role_id,
      role_name: info.role_name,
      create_role_time: dateFormatToSecond(time),
      sign: md5(
        uid +
          7623 +
          info.server_id +
          info.role_id +
          dateFormatToSecond(time) +
          '#' +
          '1f081e525e3da29af03e1129cb164de3',
      ),
    }
    $.ajax({
      type: 'POST',
      url: 'https://userapi.dev.51cywx.com/s9377/v2/other/load/channel/s9377/channel_sdk_version/1.0.0/identify/3f0267e26f16060a/fun/createRole',
      dataType: 'json',
      data: params,
      success: function (res) {
        def.resolve(res)
      },
      error: function (jqXHR) {
        console.log('Error: ' + jqXHR.status)
        def.reject(data)
      },
    })
  } else if (info.type == 'start') {
    let params = {
      event: 'enter_role',
      username: uid,
      gid: 7623,
      server_id: info.server_id,
      server_name: info.server_name,
      server_type: '',
      role_id: info.role_id,
      role: info.role_name,
      power: info.power,
      vip: info.vip || 0,
      level: info.level || 0,
      create_role_time:
        dateFormatToSecond(info.create_role_time * 1000) ||
        dateFormatToSecond(time),
    }
    console.log(params)
    window.parent.postMessage(JSON.stringify(params), '*')
    def.resolve()
  }
  return def.promise() //就在这里调用
}
function dateFormatToSecond(timestamp, separator = '-') {
  if (timestamp) {
    const time = new Date(parseInt(timestamp))
    const year = time.getFullYear()
    let month = time.getMonth() + 1
    let date = time.getDate()
    let hours = time.getHours()
    let minute = time.getMinutes()
    let second = time.getSeconds()

    month = padLeftZero(month, 2)
    date = padLeftZero(date, 2)
    hours = padLeftZero(hours, 2)
    minute = padLeftZero(minute, 2)
    second = padLeftZero(second, 2)

    return (
      year +
      separator +
      month +
      separator +
      date +
      ' ' +
      hours +
      ':' +
      minute +
      ':' +
      second
    )
  }
  return timestamp
}
function padLeftZero(str, len) {
  str = str.toString()
  return str.padStart(len, '0')
}
// 公共方法微端下载
function ChannelPublic() {
  var def = $.Deferred()
  var data = '微端下载'
  // window.open ()
  def.resolve(data)
  return def.promise() //就在这里调用
}
