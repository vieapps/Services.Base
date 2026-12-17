#region Related components
using System;
using System.Linq;
using System.Dynamic;
using System.Collections.Generic;
using System.Threading.Tasks;
using JSPool;
using JavaScriptEngineSwitcher.Core;
using JavaScriptEngineSwitcher.V8;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using net.vieapps.Components.Utility;
using net.vieapps.Components.Repository;
#endregion

namespace net.vieapps.Services
{
	public static partial class Extensions
	{
		static JsPool JsEnginePool { get; }

		static Extensions()
		{
			JsEngineSwitcher.Current.DefaultEngineName = V8JsEngine.EngineName;
			JsEngineSwitcher.Current.EngineFactories.AddV8(new V8Settings());
			Extensions.JsEnginePool = new JsPool(new JsPoolConfig
			{
				MaxEngines = UtilityService.GetAppSetting("JsEngine:MaxEngines", "8").As<int>(),
				MaxUsagesPerEngine = UtilityService.GetAppSetting("JsEngine:MaxUsagesPerEngine", "25").As<int>(),
				GetEngineTimeout = TimeSpan.FromSeconds(UtilityService.GetAppSetting("JsEngine:GetEngineTimeout", "3").As<int>())
			});
		}

		static Func<DateTime> Func_Now => () => DateTime.Now;

		static Func<string, bool, string> Func_GenerateURI => (name, lowerCase) => name.GetANSIUri(lowerCase);

		static Func<string, string> Func_GenerateID => value => UtilityService.GenerateUUID(value);

		static Func<string, string> Func_ToJSON => value => (value ?? "{}").ToJSON().ToString(Formatting.None);

		static Func<string, string> Func_ToHex => value => EncodingService.ToHex(value);

		static Func<string, string> Func_ToBase64 => value => EncodingService.ToBase64(value);

		static Func<string, string> Func_ToBase64Url => value => EncodingService.ToBase64Url(value);

		static Func<string, string> Func_EncodeBase64 => value => EncodingService.ToBase64(value);

		static Func<string, string> Func_DecodeBase64 => value => EncodingService.FromBase64(value);

		static Func<string, string> Func_EncodeBase64Url => EncodingService.Url64Encode;

		static Func<string, string> Func_DecodeBase64Url => EncodingService.Url64Decode;

		static Func<string, string, string> Func_Hash => (value, algorithm) => CryptoService.GetHash(value, algorithm).ToHex();

		static Func<string, string, string, string> Func_Encrypt => (value, key, iv) => CryptoService.Encrypt(value?.ToBytes(), key?.HexToBytes(), iv?.HexToBytes())?.ToBase64();

		static Func<string, string, string, string> Func_Decrypt => (value, key, iv) => CryptoService.Decrypt(value?.Base64ToBytes(), key?.HexToBytes(), iv?.HexToBytes())?.GetString();

		static Func<string, string, string, string> Func_Hmac => (value, key, algorithm) => CryptoService.GetHMAC(value, key, algorithm);

		static Func<string, string> Func_GetLocation => ipAddress => Extensions.GetLocationAsync(null, ipAddress, UtilityService.NewUUID, ServiceBase.ServiceComponent.CancellationToken).GetAwaiter().GetResult();

		static Action<string, string> Func_WriteLogs => (correlationID, logs) => ServiceBase.ServiceComponent.WriteServiceLog(correlationID, logs, null, ServiceBase.ServiceComponent.ServiceName, "WebHooks");

		static JObject GetError(this Exception exception, Action<JObject> onCompleted = null)
		{
			var exceptions = exception is AggregateException aggregateException ? aggregateException.InnerExceptions.ToList() : [exception];
			var error = new JObject
			{
				["status"] = "Error",
				["errors"] = new JArray(exceptions.Select(ex => ex.GetErrorDetails()))
			};
			onCompleted?.Invoke(error);
			return error;
		}

		static JObject GetErrorDetails(this Exception exception)
		{
			var code = 500;
			var message = exception.Message;
			var stacks = new JArray();
			if (exception is RemoteServerException remoteServerException)
			{
				code = (int)remoteServerException.StatusCode;
				JToken response = null;
				try
				{
					response = remoteServerException.Body?.ToJson();
				}
				catch { } // the body is not JSON (HTML, plain text, ...)
				message = response?.Get<string>("Message") ?? remoteServerException.Message;
				response?.Get<JArray>("StackTrace")?.ToList<string>().Select(stack => stack.Replace("\r", "").ToList("\n")).SelectMany(stack => stack).ForEach(stack => stacks.Add(stack));
				stacks.Add("(root)" + remoteServerException.StackTrace);
			}
			else
				stacks.Add(exception.StackTrace);
			return new JObject
			{
				["code"] = code,
				["message"] = message,
				["stack"] = stacks
			};
		}

		static Func<string, string, string> Func_CallService => (service, requestInfo) =>
		{
			try
			{
				var request = requestInfo.ToJson();
				var response = Router.GetService(service).ProcessRequestAsync(new RequestInfo
				{
					Session = new Session(request.Get<JObject>("Session")),
					ServiceName = request.Get<string>("ServiceName") ?? service,
					ObjectName = request.Get<string>("ObjectName"),
					Verb = request.Get<string>("Verb") ?? "GET",
					Query = request.Get<JObject>("Query")?.ToDictionary(token => token.ToString()),
					Header = request.Get<JObject>("Header")?.ToDictionary(token => token.ToString()),
					Body = request.Get<JObject>("Body")?.ToString(Formatting.None),
					Extra = request.Get<JObject>("Extra")?.ToDictionary(token => token.ToString()),
					CorrelationID = request.Get<string>("CorrelationID")
				}, ServiceBase.ServiceComponent.CancellationToken).GetAwaiter().GetResult();
				return new JObject
				{
					["status"] = "OK",
					["code"] = 200,
					["message"] = "Success",
					["response"] = response?.ToString(Formatting.None)
				}.ToString(Formatting.None);
			}
			catch (Exception ex)
			{
				return ex.GetError(error =>
				{
					var first = error.Get<JArray>("errors").FirstOrDefault();
					error["code"] = first.Get<int>("code");
					error["message"] = first.Get<string>("message");
				}).ToString(Formatting.None);
			}
		};

		static Action<string, string, string, string> Func_SendCommunicateMessage => (service, type, data, excludedNodeID) =>
		{
			new CommunicateMessage(service)
			{
				Type = type,
				Data = data.ToJson(),
				ExcludedNodeID = excludedNodeID
			}.Send();
		};

		static Action<string, string, string, string> Func_SendUpdateMessage => (type, data, deviceID, excludedDeviceID) =>
		{
			new UpdateMessage
			{
				Type = type,
				Data = data.ToJson(),
				DeviceID = deviceID,
				ExcludedDeviceID = excludedDeviceID
			}.Send();
		};

		static Action<string, string> Func_SendEmail => (email, server) =>
		{
			var smtp = (server ?? "{}").ToJson();
			var fromEmail = smtp.Get("from_email", "");
			var fromName = smtp.Get("from_name", "");
			var data = (email ?? "{}").ToJson();
			ServiceBase.ServiceComponent.SendEmailAsync
			(
				data.Get("from", string.IsNullOrWhiteSpace(fromEmail) ? "" : string.IsNullOrWhiteSpace(fromName) ? fromEmail : $"{fromName} <{fromEmail}>"),
				data.Get("replyTo", ""),
				data.Get("to", ""),
				data.Get("cc", ""),
				data.Get("bcc", ""),
				data.Get("subject", ""),
				data.Get("body", ""),
				smtp.Get("host", ""),
				smtp.Get("port", 0),
				smtp.Get("ssl", true),
				smtp.Get("username", ""),
				smtp.Get("password", ""),
				ServiceBase.ServiceComponent.CancellationToken
			).Execute();
		};

		static Func<string, string, string, string, bool, int, string> Func_SendHttp => (url, method, body, headers, returnErrorDetailsIfGot, waitingSeconds) =>
		{
			try
			{
				if (waitingSeconds > 0)
					Task.Delay(waitingSeconds * 1000, ServiceBase.ServiceComponent.CancellationToken).Wait();
				using (var result = new Uri(url).SendHttpRequestAsync(method ?? "GET", (headers?.ToJson() as JObject)?.ToDictionary(token => token.ToString()), body, 120, ServiceBase.ServiceComponent.CancellationToken).GetAwaiter().GetResult())
					return result.ReadAsStringAsync(ServiceBase.ServiceComponent.CancellationToken).GetAwaiter().GetResult();
			}
			catch (Exception exception)
			{
				return returnErrorDetailsIfGot ? exception.GetError().ToString(Formatting.None) : null;
			}
		};

		/// <summary>
		/// Gets the common embed objects
		/// </summary>
		/// <param name="embedObjects"></param>
		/// <returns></returns>
		public static Dictionary<string, object> GetEmbedObjects(IDictionary<string, object> embedObjects = null)
			=> new Dictionary<string, object>(embedObjects ?? new Dictionary<string, object>(), StringComparer.OrdinalIgnoreCase)
			{
				["__sf_Now"] = Extensions.Func_Now,
				["__sf_GenerateURI"] = Extensions.Func_GenerateURI,
				["__sf_GenerateID"] = Extensions.Func_GenerateID,
				["__sf_ToJSON"] = Extensions.Func_ToJSON,
				["__sf_ToHex"] = Extensions.Func_ToHex,
				["__sf_ToBase64"] = Extensions.Func_ToBase64,
				["__sf_ToBase64Url"] = Extensions.Func_ToBase64Url,
				["__sf_EncodeBase64"] = Extensions.Func_EncodeBase64,
				["__sf_DecodeBase64"] = Extensions.Func_DecodeBase64,
				["__sf_EncodeBase64Url"] = Extensions.Func_EncodeBase64Url,
				["__sf_DecodeBase64Url"] = Extensions.Func_DecodeBase64Url,
				["__sf_Hash"] = Extensions.Func_Hash,
				["__sf_Hmac"] = Extensions.Func_Hmac,
				["__sf_Encrypt"] = Extensions.Func_Encrypt,
				["__sf_Decrypt"] = Extensions.Func_Decrypt,
				["__sf_GetLocation"] = Extensions.Func_GetLocation,
				["__sf_WriteLogs"] = Extensions.Func_WriteLogs,
				["__sf_CallService"] = Extensions.Func_CallService,
				["__sf_SendCommunicateMessage"] = Extensions.Func_SendCommunicateMessage,
				["__sf_SendUpdateMessage"] = Extensions.Func_SendUpdateMessage,
				["__sf_SendEmail"] = Extensions.Func_SendEmail,
				["__sf_SendHttp"] = Extensions.Func_SendHttp,
			};

		/// <summary>
		/// Gets the common embed types
		/// </summary>
		/// <param name="embedTypes"></param>
		/// <returns></returns>
		public static Dictionary<string, Type> GetEmbedTypes(IDictionary<string, Type> embedTypes = null)
			=> new Dictionary<string, Type>(embedTypes ?? new Dictionary<string, Type>(), StringComparer.OrdinalIgnoreCase)
			{
				["Uri"] = typeof(Uri),
				["DateTime"] = typeof(DateTime),
			};
		
	/// <summary>
	/// Gets the common Javascript helpers
	/// </summary>
	public static string JsFunctions { get; } = @"
		var __now = function() {
			return new Date().toJSON();
		};
		var __today = function() {
			var date = __now();
			return date.substring(0, date.indexOf('T')).replace(/\-/g, '/');
		};
		var __dateDiff = function(date, mode) {
			var milliseconds = Math.abs(new Date().getTime() - date.getTime());
			return 'days' === mode
				? Math.round(milliseconds / (1000 * 60 * 60 * 24))
				: 'hours' === mode
					? Math.round(milliseconds / (1000 * 60 * 60))
					: 'minutes' === mode
						? Math.round(milliseconds / (1000 * 60))
						: Math.round(milliseconds / 1000);
		};
		var __dateAdd = function(date, added, mode) {
			date = date || new Date();
			if ('years' === mode) {
				date.setFullYear(date.getFullYear() + added);
			}
			else if ('months' === mode) {
				date.setMonth(date.getMonth() + added);
			}
			else if ('days' === mode) {
				date.setDate(date.getDate() + added);
			}
			else if ('hours' === mode) {
				date.setHours(date.getHours() + added);
			}
			else if ('minutes' === mode) {
				date.setMinutes(date.getMinutes() + added);
			}
			else if ('seconds' === mode) {
				date.setSeconds(date.getSeconds() + added);
			}
			else {
				date.setMilliseconds(date.getMilliseconds() + added);
			}
			return date;
		};
		var __generateURI = function(value, lowerCase) {
			return __sf_GenerateURI(value, lowerCase !== undefined ? !!lowerCase : true);
		};
		var __generateID = function(value) {
			return __sf_GenerateID(value);
		};
		var __toQuery = function(params) {
			return Object.keys(params).map(key => {
				var value = params[key];
				return value === undefined ? undefined : key + (!!value ? `=${value}` : '');
			}).filter(value => value !== undefined).join('&');
		};
		var __toJSON = function(params) {
			return JSON.parse(__sf_ToJSON(params));
		};
		var __toDateTime = function(value) {
			if (value !== undefined) {
				if (value instanceof Date || (typeof value === 'string' && value.trim() !== '')) {
					var date = new Date(value);
					return new DateTime(date.getFullYear(), date.getMonth(), date.getDate(), date.getHours(), date.getMinutes(), date.getSeconds(), date.getMilliseconds());
				}
				return typeof value === 'number' ? new DateTime(value) : new DateTime();
			}
			return new DateTime();
		};
		var __toHex = function(value) {
			return __sf_ToHex(value);
		};
		var __toBase64 = function(value) {
			return __sf_ToBase64(value);
		};
		var __toBase64Url = function(value) {
			return __sf_ToBase64Url(value);
		};
		var __encodeBase64 = function(value) {
			return __sf_EncodeBase64(value);
		};
		var __decodeBase64 = function(value) {
			return __sf_DecodeBase64(value);
		};
		var __encodeBase64Url = function(value) {
			return __sf_EncodeBase64Url(value);
		};
		var __decodeBase64Url = function(value) {
			return __sf_DecodeBase64Url(value);
		};
		var __hash = function(value, algorithm) {
			return __sf_Hash(value, algorithm);
		};
		var __hmac = function(value, key, algorithm) {
			return __sf_Hmac(value, key, algorithm);
		};
		var __encrypt = function(value, key, iv) {
			return __sf_Encrypt(value, key, iv);
		};
		var __decrypt = function(value, key, iv) {
			return __sf_Decrypt(value, key, iv);
		};
		var __getLocation = function(value) {
			return __sf_GetLocation(value);
		};
		var __writeLogs = function(correlationID, logs) {
			__sf_WriteLogs(correlationID, logs);
		};
		var __callService = function(service, requestInfo) {
			return __sf_CallService(service, typeof requestInfo === 'string' ? requestInfo : JSON.stringify(requestInfo));
		};
		var __sendCommunicateMessage = function(service, type, data, excludedNodeID) {
			__sf_SendCommunicateMessage(service, type, data, excludedNodeID || '');
		};
		var __sendUpdateMessage = function(type, data, deviceID, excludedDeviceID) {
			__sf_SendUpdateMessage(type, data, deviceID || '*', excludedDeviceID || '');
		};
		var __sendEmail = function(email, server) {
			__sf_SendEmail(typeof email === 'string' ? email : JSON.stringify(email), typeof server === 'string' ? server : JSON.stringify(server));
		};
		var __sendHttp = function(url, method, body, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			var response = __sf_SendHttp(url, method, typeof body === 'string' ? body : JSON.stringify(body), typeof headers === 'string' ? headers : JSON.stringify(headers), typeof throwErrorIfGot === 'boolean' && true === throwErrorIfGot, typeof waitingSeconds === 'number' ? waitingSeconds : 0);
			if (!!response && response.indexOf('""status"":""Error""') > 0) {
				throw new Error(response);
			}
			return response;
		};
		var __httpGet = function(url, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			return __sendHttp(url, 'GET', '', headers, throwErrorIfGot, waitingSeconds);
		};
		var __httpPost = function(url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			return __sendHttp(url, 'POST', body, headers, throwErrorIfGot, waitingSeconds);
		};
		var __httpPut = function(url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			return __sendHttp(url, 'PUT', body, headers, throwErrorIfGot, waitingSeconds);
		};
		var __httpPatch = function(url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			return __sendHttp(url, 'PATCH', body, headers, throwErrorIfGot, waitingSeconds);
		};
		var __httpDelete = function(url, headers, throwErrorIfGot = false, waitingSeconds = 0) {
			return __sendHttp(url, 'DELETE', '', headers, throwErrorIfGot, waitingSeconds);
		};
		var __httpFetch = function(request, onSuccess, onError, waitingSeconds = 0) {
			var url = (request || {}).url || '';
			var method = (request || {}).method || 'GET';
			var body = (request || {}).body || {};
			var headers = (request || {}).headers || {};
			var response = __sf_SendHttp(url, method, JSON.stringify(body), JSON.stringify(headers), true, typeof waitingSeconds === 'number' ? waitingSeconds : 0);
			if (!!response && response.indexOf('""status"":""Error""') > 0) {
				if (typeof onError === 'function') {
					onError(JSON.parse(response));
				}
			}
			else if (typeof onSuccess === 'function') {
				onSuccess(JSON.parse(response));
			}
		};
		var __http = {
			get: (url, headers, throwErrorIfGot = false, waitingSeconds = 0) => JSON.parse(__httpGet(url, headers, throwErrorIfGot, waitingSeconds)),
			post: (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => JSON.parse(__httpPost(url, body, headers, throwErrorIfGot, waitingSeconds)),
			put: (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => JSON.parse(__httpPut(url, body, headers, throwErrorIfGot, waitingSeconds)),
			patch: (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => JSON.parse(__httpPatch(url, body, headers, throwErrorIfGot, waitingSeconds)),
			delete: (url, headers, throwErrorIfGot = false, waitingSeconds = 0) => JSON.parse(__httpDelete(url, headers, throwErrorIfGot, waitingSeconds)),
			fetch: (request, onSuccess, onError, waitingSeconds = 0) => __httpFetch(request, onSuccess, onError, waitingSeconds)
		};
		var __getHttp = (url, headers, throwErrorIfGot = false, waitingSeconds = 0) => __httpGet(url, headers, throwErrorIfGot, waitingSeconds);
		var __postHttp = (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => __httpPost(url, body, headers, throwErrorIfGot, waitingSeconds);
		var __putHttp = (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => __httpPut(url, body, headers, throwErrorIfGot, waitingSeconds);
		var __patchHttp = (url, body, headers, throwErrorIfGot = false, waitingSeconds = 0) => __httpPatch(url, body, headers, throwErrorIfGot, waitingSeconds);
		var __deleteHttp = (url, headers, throwErrorIfGot = false, waitingSeconds = 0) => __httpDelete(url, headers, throwErrorIfGot, waitingSeconds);
		var __fetch = (request, onSuccess, onError, waitingSeconds = 0) => __httpFetch(request, onSuccess, onError, waitingSeconds);
		".Replace("\t", "");

		/// <summary>
		/// Casts the returning value of an Javascript expression
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <param name="jsValue"></param>
		/// <returns></returns>
		public static T JsCast<T>(object jsValue)
			=> jsValue == null || jsValue is Undefined
				? default
				: jsValue is string @string && typeof(T).Equals(typeof(DateTime)) && @string.Contains('T') && @string.Contains('Z') && DateTime.TryParse(@string, out var datetime)
					? datetime.As<T>()
					: jsValue.As<T>();

		/// <summary>
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="jsFunctions">The additional Javascript helpers</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, JToken @object, JToken requestInfo, JToken @params, string jsFunctions)
		{
			expression = !string.IsNullOrWhiteSpace(expression) && expression.StartsWith("@[") && expression.EndsWith("]")
				? expression.Left(expression.Length - 1).Substring(2).Trim()
				: (expression ?? "").Trim();
			return Extensions.JsFunctions
				+ Environment.NewLine
				+ (string.IsNullOrWhiteSpace(jsFunctions) ? "" : jsFunctions + Environment.NewLine)
				+ $"var __object = {@object?.ToString(Formatting.None) ?? "{}"};"
				+ @"
				__object.__evaluate = function(__request, __params) {
					var __format = function(template, params, all) {
						var add = typeof all === 'boolean' && true === all;
						if (!!!params) {
							params = {};
							add = true;
						}
						if (add) {
							Object.assign(params, __params || {});
							Object.assign(params, __request.Query || {});
							Object.assign(params, __request.Header || {});
							Object.assign(params, __request.Body || {});
						}
						Object.keys(params).forEach(key => {
							template = template.replace(new RegExp(`\\{\\{${key}\\}\\}`, 'g'), (params[key] || '').toString());
						});
						return template;
					};
					var __query = (names, query) => {
						query = query || __request.Query;
						var parameters = names.map(name => {
							var key = 'x-' + name;
							var value = query[key];
							return value === undefined ? undefined : key + (!!value ? `=${value}` : '');
						}).filter(value => value !== undefined).join('&');
						return !!parameters ? '&' + parameters : '';
					};
				".Replace("\t", "")
				+ (string.IsNullOrWhiteSpace(expression) || expression.Equals(";") ? "return undefined;" : $"{(expression.IndexOf("return") < 0 ? "return " : "")}{expression}{(expression.EndsWith(";") ? "" : ";")}")
				+ Environment.NewLine
				+ "};"
				+ Environment.NewLine
				+ $"__object.__evaluate({requestInfo?.ToString(Formatting.None) ?? "{}"}, {@params?.ToString(Formatting.None) ?? "{}"});";
		}

		/// <summary>
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, JToken @object, JToken requestInfo = null, JToken @params = null)
			=> expression?.GetJsExpression(@object, requestInfo, @params, null);

		/// <summary>s
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="jsFunctions">The additional Javascript helper functions</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, ExpandoObject @object, ExpandoObject requestInfo, ExpandoObject @params, string jsFunctions)
			=> expression?.GetJsExpression(@object?.ToJson(), requestInfo?.ToJson(), @params?.ToJson(), jsFunctions);

		/// <summary>s
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, ExpandoObject @object, ExpandoObject requestInfo = null, ExpandoObject @params = null)
			=> expression?.GetJsExpression(@object, requestInfo, @params, null);

		/// <summary>
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="jsFunctions">The additional Javascript helper functions</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, object @object, RequestInfo requestInfo, ExpandoObject @params, string jsFunctions)
			=> expression?.GetJsExpression(@object is IBusinessEntity bizObject ? bizObject.ToExpandoObject() : @object?.ToExpandoObject(), requestInfo?.AsExpandoObject, @params, jsFunctions);

		/// <summary>
		/// Gets the Javascript expression for evaluating
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <returns></returns>
		public static string GetJsExpression(this string expression, object @object = null, RequestInfo requestInfo = null, ExpandoObject @params = null)
			=> expression?.GetJsExpression(@object, requestInfo, @params, null);

		/// <summary>
		/// Evaluates a JavaScript expression
		/// </summary>
		/// <param name="expression">The JavaScript expression to evaluate, ending with a 'return' statement to return a value</param>
		/// <param name="object">The current processing object, exposed as '__object' and bound to 'this'</param>
		/// <param name="requestInfo">The requesting information, exposed as '__request'</param>
		/// <param name="params">The additional parameters, exposed as '__params'</param>
		/// <param name="jsFunctions">The additional JavaScript helper functions</param>
		/// <param name="embedObjects">The collection of host objects to expose as global variables</param>
		/// <param name="embedTypes">The collection of host types to expose as global types</param>
		/// <param name="timeout">The execution timeout in milliseconds</param>
		/// <returns>The evaluated value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, JToken @object, JToken requestInfo, JToken @params, string jsFunctions, IDictionary<string, object> embedObjects, IDictionary<string, Type> embedTypes = null, int timeout = 0)
		{
			if (!string.IsNullOrWhiteSpace(expression))
			{
				var jsEngine = Extensions.JsEnginePool.GetEngine();
				var jsExpression = string.Empty;
				var isTimeOut = false;
				try
				{
					jsExpression = expression.GetJsExpression(@object, requestInfo, @params, jsFunctions);
					timeout = timeout > 0 ? timeout : UtilityService.GetAppSetting("JsEngine:ExecutionTimeout", "0").As<int>();
					Extensions.GetEmbedObjects(embedObjects).Where(kvp => !string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null).ForEach(kvp => jsEngine.EmbedHostObject(kvp.Key, kvp.Value));
					Extensions.GetEmbedTypes(embedTypes).Where(kvp => !string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null).ForEach(kvp => jsEngine.EmbedHostType(kvp.Key, kvp.Value));
					var jsValue = timeout > 0
						? UtilityService.ExecuteTask(() => jsEngine.Evaluate(jsExpression), timeout, () =>
						{
							isTimeOut = true;
							jsEngine.Interrupt();
						}, 1000).GetAwaiter().GetResult()
						: jsEngine.Evaluate(jsExpression);
					return jsValue is Undefined ? null : jsValue;
				}
				catch (Exception ex)
				{
					if (ex is JsRuntimeException)
						throw new ServiceOperationException($"Error occurred while running JS code => {ex.Message}\n\nSource:\n{jsExpression}", ex);
					if (ex is TimeoutException && isTimeOut)
						throw new TimeoutException("JS execution timeout", ex);
					throw;
				}
				finally
				{
					// interrupted by time-out => remove the engine from the pool (a new engine will be created to replace), otherwise return it to the pool
					if (isTimeOut)
						Extensions.JsEnginePool.DisposeEngine(jsEngine, true);
					else
						jsEngine.Dispose();
				}
			}
			return null;
		}

		/// <summary>
		/// Evaluates an Javascript expression
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="embedObjects">The collection that presents objects are embed as global variables, can be simple classes (generic is not supported), strucs or delegates</param>
		/// <param name="embedTypes">The collection that presents objects are embed as global types</param>
		/// <param name="timeout">The time-out miliseconds to interup the script executions</param>
		/// <returns>The object that presents the returning value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, JToken @object, JToken requestInfo = null, JToken @params = null, IDictionary<string, object> embedObjects = null, IDictionary<string, Type> embedTypes = null, int timeout = 0)
			=> expression?.JsEvaluate(@object, requestInfo, @params, null, embedObjects, embedTypes, timeout);

		/// <summary>
		/// Evaluates an Javascript expression
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="jsFunctions">The additional Javascript helper functions</param>
		/// <param name="embedObjects">The collection that presents objects are embed as global variables, can be simple classes (generic is not supported), strucs or delegates</param>
		/// <param name="embedTypes">The collection that presents objects are embed as global types</param>
		/// <param name="timeout">The time-out miliseconds to interup the script executions</param>
		/// <returns>The object that presents the returning value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, ExpandoObject @object, ExpandoObject requestInfo, ExpandoObject @params, string jsFunctions, IDictionary<string, object> embedObjects, IDictionary<string, Type> embedTypes = null, int timeout = 0)
			=> expression?.JsEvaluate(@object?.ToJson(), requestInfo?.ToJson(), @params?.ToJson(), jsFunctions, embedObjects, embedTypes, timeout);

		/// <summary>
		/// Evaluates an Javascript expression
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="embedObjects">The collection that presents objects are embed as global variables, can be simple classes (generic is not supported), strucs or delegates</param>
		/// <param name="embedTypes">The collection that presents objects are embed as global types</param>
		/// <param name="timeout">The time-out miliseconds to interup the script executions</param>
		/// <returns>The object that presents the returning value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, ExpandoObject @object, ExpandoObject requestInfo = null, ExpandoObject @params = null, IDictionary<string, object> embedObjects = null, IDictionary<string, Type> embedTypes = null, int timeout = 0)
			=> expression?.JsEvaluate(@object, requestInfo, @params, null, embedObjects, embedTypes, timeout);

		/// <summary>
		/// Evaluates an Javascript expression
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="jsFunctions">The additional Javascript helper functions</param>
		/// <param name="embedObjects">The collection that presents objects are embed as global variables, can be simple classes (generic is not supported), strucs or delegates</param>
		/// <param name="embedTypes">The collection that presents objects are embed as global types</param>
		/// <param name="timeout">The time-out miliseconds to interup the script executions</param>
		/// <returns>The object that presents the returning value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, object @object, RequestInfo requestInfo, ExpandoObject @params, string jsFunctions, IDictionary<string, object> embedObjects, IDictionary<string, Type> embedTypes = null, int timeout = 0)
			=> expression?.JsEvaluate(@object is IBusinessEntity bizObject ? bizObject.ToExpandoObject() : @object?.ToExpandoObject(), requestInfo?.AsExpandoObject, @params, jsFunctions, embedObjects, embedTypes, timeout);

		/// <summary>
		/// Evaluates an Javascript expression
		/// </summary>
		/// <param name="expression">The string that presents an Javascript expression for evaluating, the expression must end by statement 'return ..;' to return a value</param>
		/// <param name="object">The object that presents information of current processing object (the variable named as '__object' and bound to 'this' instance)</param>
		/// <param name="requestInfo">The object that presents the requesting information (the variable named as '__request')</param>
		/// <param name="params">The object that presents the additional parameters (the variable named as '__params')</param>
		/// <param name="embedObjects">The collection that presents objects are embed as global variables, can be simple classes (generic is not supported), strucs or delegates</param>
		/// <param name="embedTypes">The collection that presents objects are embed as global types</param>
		/// <param name="timeout">The time-out miliseconds to interup the script executions</param>
		/// <returns>The object that presents the returning value - supported types: Undefined, Boolean, Int, Double, String</returns>
		public static object JsEvaluate(this string expression, object @object = null, RequestInfo requestInfo = null, ExpandoObject @params = null, IDictionary<string, object> embedObjects = null, IDictionary<string, Type> embedTypes = null, int timeout = 0)
			=> expression?.JsEvaluate(@object, requestInfo, @params, null, embedObjects, embedTypes, timeout);
	}
}