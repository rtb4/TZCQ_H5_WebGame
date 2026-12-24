function getUrlParam(name) {
  var reg = new RegExp('(^|&)' + name + '=([^&]*)(&|$)') //构造一个含有目标参数的正则表达式对象
  var r = window.location.search.substr(1).match(reg) //匹配目标参数
  if (r != null) {
    try {
      // unescape会把UTF-8编码的中文按Latin-1解码导致乱码，改用decodeURIComponent
      return decodeURIComponent(r[2])
    } catch (e) {
      // 兼容escape()的%uXXXX等格式，decodeURIComponent会抛错时回退到unescape
      return unescape(r[2])
    }
  }
  return null //返回参数值
}
$(document).ready(function () {
  JuheLogin()
})

window.addEventListener(
  'message',
  function (e) {
    if (e.data.operation == 'JuheRole') JuheRole(e.data.param)
    else if (e.data.operation == 'JuhePay') JuhePay(e.data.param)
    else if (e.data.operation == 'JuheSwitchAccount') JuheSwitchAccount()
    else if (e.data.operation == 'JuhePublic') JuhePublic(e.data)
  },
  false,
)
/*
 *	登录
 */
function JuheLogin() {
  var def = $.Deferred()
  juheSdkLogin().then(
    function (d) {
      def.resolve(d)
    },
    function (d) {
      def.reject(d)
    },
  )
  return def.promise() //就在这里调用
}
/*
 *	上报
 */
function JuheRole(info) {
  var def = $.Deferred()
  juheSdkRole(info).then(
    function (d) {
      def.resolve(d)
    },
    function (d) {
      def.reject(d)
    },
  )
  return def.promise() //就在这里调用
}
/*
 *	支付
 */
function JuhePay(info) {
  var def = $.Deferred()
  juheSdkPay(info).then(
    function (d) {
      def.resolve(d)
    },
    function (d) {
      def.reject(d)
    },
  )
  return def.promise() //就在这里调用
}
/*
 *	切换账号
 */
function JuheSwitchAccount() {
  ChannelSwitchAccount()
}
/*
 *	游戏调用公共类
 */
function JuhePublic(info) {
  var def = $.Deferred()
  if (info.type != 0) {
    juheSdkPublic(info).then(
      function (d) {
        def.resolve(d)
      },
      function (d) {
        def.reject(d)
      },
    )
  } else {
    console.log('没用有调用')
  }
  return def.promise() //就在这里调用
}
