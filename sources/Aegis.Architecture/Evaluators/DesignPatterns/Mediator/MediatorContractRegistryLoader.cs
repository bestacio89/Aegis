using Aegis.Shared.Architecture.Models.Policies.Architecture;
namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
public static class MediatorContractRegistryLoader
{
 public static MediatorContractRegistry Load(DesignPatternPolicy policy)
 {
  ArgumentNullException.ThrowIfNull(policy);
  var items=BuiltIns().ToList();
  items.AddRange(policy.MediatorContractEntries.Select(CreatePolicy));
  var duplicate=items.GroupBy(Identity,StringComparer.Ordinal).FirstOrDefault(g=>g.Count()>1);
  if(duplicate is not null) throw new InvalidOperationException($"Duplicate mediator contract definition: {duplicate.Key}");
  return new MediatorContractRegistry(items);
 }
 private static MediatorContractDefinition CreatePolicy(MediatorContractPolicyEntry e)
 {
  ArgumentNullException.ThrowIfNull(e);
  var role=Enum.TryParse<MediatorContractRole>(e.Role,true,out var r)?r:throw new InvalidOperationException($"Unsupported mediator contract role '{e.Role}'.");
  var kind=string.IsNullOrWhiteSpace(e.MessageKind)?MediatorMessageKind.Unknown:Enum.TryParse<MediatorMessageKind>(e.MessageKind,true,out var k)?k:throw new InvalidOperationException($"Unsupported mediator message kind '{e.MessageKind}'.");
  Required(e.Language,nameof(e.Language)); Required(e.Library,nameof(e.Library)); Required(e.FullyQualifiedName,nameof(e.FullyQualifiedName));
  if(e.GenericArity<0) throw new InvalidOperationException("Mediator contract generic arity cannot be negative.");
  if(e.HandledMessageTypeArgumentPosition is <0 || e.HandledMessageTypeArgumentPosition>=e.GenericArity) throw new InvalidOperationException("Handled message type argument position must identify an existing generic argument.");
  return new(){Language=e.Language.Trim(),Library=e.Library.Trim(),PackageId=Optional(e.PackageId),VersionRange=Optional(e.VersionRange),Role=role,MessageKind=kind,FullyQualifiedName=e.FullyQualifiedName.Trim(),GenericArity=e.GenericArity,HandledMessageTypeArgumentPosition=e.HandledMessageTypeArgumentPosition,SourceNote=Optional(e.SourceNote),Source=MediatorContractDefinitionSource.Policy};
 }
 private static IEnumerable<MediatorContractDefinition> BuiltIns()
 {
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Dispatchers.IDispatcher",MediatorContractRole.Dispatcher);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.IMessage",MediatorContractRole.Message);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.ICommand",MediatorContractRole.Message,MediatorMessageKind.Command);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.IQuery",MediatorContractRole.Message,MediatorMessageKind.Query,1);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.INotification",MediatorContractRole.Message,MediatorMessageKind.Notification);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.IEvent",MediatorContractRole.Message,MediatorMessageKind.Event);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.IStreamQuery",MediatorContractRole.Message,MediatorMessageKind.Stream,1);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Handlers.ICommandHandler",MediatorContractRole.Handler,arity:1,arg:0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Handlers.ICommandHandler",MediatorContractRole.Handler,arity:2,arg:0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Handlers.IQueryHandler",MediatorContractRole.Handler,arity:2,arg:0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Handlers.IEventHandler",MediatorContractRole.Handler,MediatorMessageKind.Event,1,0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.INotificationHandler",MediatorContractRole.Handler,MediatorMessageKind.Notification,1,0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Messages.IStreamQueryHandler",MediatorContractRole.Handler,MediatorMessageKind.Stream,1,0);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Pipelines.Core.IPipeline",MediatorContractRole.PipelineStage,arity:2);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Pipelines.Processors.IPreProcessor",MediatorContractRole.PipelineStage,arity:1);
  yield return D("Franz.Common.Mediator","Franz.Common.Mediator.Pipelines.Processors.IPostProcessor",MediatorContractRole.PipelineStage,arity:2);
  yield return D("MediatR","MediatR.IMediator",MediatorContractRole.Dispatcher);
  yield return D("MediatR","MediatR.ISender",MediatorContractRole.Dispatcher);
  yield return D("MediatR","MediatR.IPublisher",MediatorContractRole.Dispatcher);
  yield return D("MediatR","MediatR.IRequest",MediatorContractRole.Message,packageId:"MediatR.Contracts");
  yield return D("MediatR","MediatR.IRequest",MediatorContractRole.Message,MediatorMessageKind.Command,1,packageId:"MediatR.Contracts");
  yield return D("MediatR","MediatR.INotification",MediatorContractRole.Message,MediatorMessageKind.Notification,packageId:"MediatR.Contracts");
  yield return D("MediatR","MediatR.IStreamRequest",MediatorContractRole.Message,MediatorMessageKind.Stream,1,packageId:"MediatR.Contracts");
  yield return D("MediatR","MediatR.IRequestHandler",MediatorContractRole.Handler,arity:1,arg:0);
  yield return D("MediatR","MediatR.IRequestHandler",MediatorContractRole.Handler,arity:2,arg:0);
  yield return D("MediatR","MediatR.INotificationHandler",MediatorContractRole.Handler,MediatorMessageKind.Notification,1,0);
  yield return D("MediatR","MediatR.IStreamRequestHandler",MediatorContractRole.Handler,MediatorMessageKind.Stream,2,0);
  yield return D("MediatR","MediatR.IPipelineBehavior",MediatorContractRole.PipelineStage,arity:2);
  yield return D("MediatR","MediatR.Pipeline.IRequestPreProcessor",MediatorContractRole.PipelineStage,arity:1);
  yield return D("MediatR","MediatR.Pipeline.IRequestPostProcessor",MediatorContractRole.PipelineStage,arity:2);
 }
 private static MediatorContractDefinition D(string library,string fqn,MediatorContractRole role,MediatorMessageKind kind=MediatorMessageKind.Unknown,int arity=0,int? arg=null,string? packageId=null) =>
  new(){Language="C#",Library=library,PackageId=packageId??library,Role=role,MessageKind=kind,FullyQualifiedName=fqn,GenericArity=arity,HandledMessageTypeArgumentPosition=arg,SourceNote="Verified built-in catalog contract.",Source=MediatorContractDefinitionSource.BuiltInCatalog};
 private static string Identity(MediatorContractDefinition x)=>string.Join("|",x.Language,x.Library,x.PackageId,x.VersionRange,x.Role,x.MessageKind,x.FullyQualifiedName,x.GenericArity,x.HandledMessageTypeArgumentPosition,x.SourceNote,x.Source);
 private static void Required(string s,string n){if(string.IsNullOrWhiteSpace(s))throw new InvalidOperationException($"Mediator contract {n} is required.");}
 private static string? Optional(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
}