/**
* 登录URL
*/
var loginUrl = 'https://userapi.dev.51cywx.com/'+ parameter.sdk_channel +'/v2/user/login';
/**
* 上报数据URL
*/
var RoleUrl = 'https://juhe-new.cn-hangzhou.log.aliyuncs.com/logstores/role-info/track?APIVersion=0.6.0';
// 激活上报
var activeUrl = 'https://juhe-new.cn-hangzhou.log.aliyuncs.com/logstores/activation/track?APIVersion=0.6.0';
/**
* 支付URL
*/
var PayUrl = 'https://papi.dev.51cywx.com/'+ parameter.sdk_channel +'/v2/game/create_order'