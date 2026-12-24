var loginPay = {}
var paylevel
//登录
function juheSdkLogin() {
  var def = $.Deferred()
  ChannelLogin().then(function (d) {
    loginPay = d
    if (yesIE === 1) {
      if (!!window.ActiveXObject || 'ActiveXObject' in window) {
        // document.body.innerHTML = '<h1>你的浏览器已过时，请更新你的浏览器</h1>';
        console.log('IE ..........')
        // $("#ARframe2").show();
        $('#ARframe').show()
        $('#ARframe').attr('src', yesIEURL)
        return
      } else {
        logon(d)
      }
    } else {
      logon(d)
    }
  })
  return def.promise() //就在这里调用
}
//上报信息
function juheSdkRole(info) {
  ChannelRole(info).then(function (d) {
    // console.log("ChannelRole");
  })
  var def = $.Deferred()
  info._time = new Date().valueOf()
  info._nonce = wxuuid()
  var data = Object.assign({}, info, parameter)
  data.sign = objKeySort(data)
  paylevel = info.level
  $.ajax({
    type: 'GET',
    url: RoleUrl,
    dataType: 'json',
    data: data,
    success: function (data) {
      def.resolve(data)
    },
    error: function (jqXHR) {
      // console.log("Error: "+jqXHR.status);
      def.reject(data)
    },
  })
  return def.promise() //就在这里调用
}
// 激活上报
function juheSdkActive() {
  if (typeof Object.assign != 'function') {
    assignObject()
  }
  if (window.localStorage.getItem('deviceId')) {
    return
  }
  var info2 = {}
  var def = $.Deferred()
  info2._time = new Date().valueOf()
  info2.time = new Date().valueOf()
  info2._nonce = wxuuid()
  var data = Object.assign({}, info2, parameter)
  data.sign = objKeySort(data)
  paylevel = info2.level
  $.ajax({
    type: 'GET',
    url: activeUrl,
    dataType: 'json',
    data: data,
    success: function (data) {
      window.localStorage.setItem('deviceId', 'deviceId')
      def.resolve(data)
    },
    error: function (jqXHR) {
      window.localStorage.setItem('deviceId', 'deviceId')
      console.log('Error: ' + jqXHR.status)
      def.reject(data)
    },
  })
  return def.promise() //就在这里调用
}
//支付
function juheSdkPay(info) {
  console.log('juhe下单', uid, info)
  var def = $.Deferred()
  var data = Object.assign({}, info, parameter)
  if (info.data == {} || info.data == undefined) data.data = {}
  data.data.uid = uid
  data.sign = objKeySort(data)
  $.ajax({
    type: 'POST',
    url: PayUrl,
    dataType: 'json',
    data: data,
    success: function (res) {
      def.resolve(res)
      ChannelPay(res).then(function (d) {
        console.log('ChannelPay')
        console.log(d)
      })
    },
    error: function (jqXHR) {
      console.log('Error: ' + jqXHR.status)
      def.reject(data)
    },
  })
  return def.promise() //就在这里调用
}
//公共方法
function juheSdkPublic(info) {
  var def = $.Deferred()
  ChannelPublic(info).then(function (d) {
    console.log('ChannelPublic')
    def.resolve(d)
  })
  return def.promise() //就在这里调用
}

// 签名排序
function objKeySort(arys, key) {
  //先用Object内置类的keys方法获取要排序对象的属性名，再利用Array原型上的sort方法对获取的属性名进行排序，newkey是一个数组
  var newkey = Object.keys(arys).sort()
  //console.log('newkey='+newkey);
  var newObj = {} //创建一个新的对象，用于存放排好序的键值对
  for (var i = 0; i < newkey.length; i++) {
    //遍历newkey数组
    newObj[newkey[i]] = arys[newkey[i]]
    //向新创建的对象中按照排好的顺序依次增加键值对
  }
  var obj = ''
  for (var index in newObj) {
    obj += index + '=' + newObj[index] + '&'
  }
  if (key === undefined) {
    obj = obj.substr(0, obj.length - 1)
  } else {
    obj = obj.substr(0, obj.length - 1) + key
  }
  var objs = md5(obj)
  return objs //返回排好序的新对象
}

function wxuuid() {
  var s = []
  var hexDigits = '0123456789abcdef'
  for (var i = 0; i < 36; i++) {
    s[i] = hexDigits.substr(Math.floor(Math.random() * 0x10), 1)
  }
  s[14] = '4' // bits 12-15 of the time_hi_and_version field to 0010
  s[19] = hexDigits.substr((s[19] & 0x3) | 0x8, 1) // bits 6-7 of the clock_seq_hi_and_reserved to 01
  s[8] = s[13] = s[18] = s[23] = '-'
  var uuid = s.join('').replace('-', '')
  return uuid
}

function logon(d) {
  if (typeof Object.assign != 'function') {
    assignObject()
  }
  var data = Object.assign({}, d, parameter)
  data.sign = objKeySort(data)
  $.ajax({
    type: 'POST',
    url: loginUrl,
    dataType: 'json',
    data: data,
    success: function (data) {
      if (data.status == 0) {
        console.log('关')
        console.log(urlenv)
        $('#ARframe').show()
        if (urlenv === '' || urlenv === undefined) {
          console.log('url', data.data.url)
          $('#ARframe').attr('src', data.data.url)
        } else {
          console.log('url', data.data.url + urlenv)
          $('#ARframe').attr('src', data.data.url + urlenv)
        }
      } else {
        if (windowurl && windowurl != undefined && windowurl != '') {
          window.location.href = windowurl
          console.log(windowurl)
        } else {
          console.log(data.msg)
          console.log('2222')
        }
      }
    },
    error: function (jqXHR) {
      console.log('Error: ' + jqXHR.status)
    },
  })
}

function assignObject() {
  if (typeof Object.assign != 'function') {
    Object.assign = function (target) {
      'use strict'
      if (target == null) {
        throw new TypeError('Cannot convert undefined or null to object')
      }

      target = Object(target)
      for (var index = 1; index < arguments.length; index++) {
        var source = arguments[index]
        if (source != null) {
          for (var key in source) {
            if (Object.prototype.hasOwnProperty.call(source, key)) {
              target[key] = source[key]
            }
          }
        }
      }
      return target
    }
  }
}
