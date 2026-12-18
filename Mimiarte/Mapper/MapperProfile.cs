using AutoMapper;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;

namespace Mimiarte.Api.Mapper
{
    public class MapperProfile : Profile
    {
        public MapperProfile()
        {
            CreateMap<Collection, CollectionViewModel>()
                .ForMember(d => d.CoverFraming, o => o.MapFrom(s => s.CoverFraming == null ? null : FramingHelper.Parse(s.CoverFraming)));
            CreateMap<CollectionRequest, Collection>()
                .ForMember(d => d.Slug, o => o.Ignore())
                .ForMember(d => d.CreatedAt, o => o.Ignore())
                .ForMember(d => d.ThemeCount, o => o.Ignore())
                .ForMember(d => d.ArtworkCount, o => o.Ignore())
                .ForMember(d => d.CoverImagePath, o => o.Ignore())
                .ForMember(d => d.CoverAlt, o => o.Ignore())
                .ForMember(d => d.CoverFraming, o => o.Ignore());

            CreateMap<Artwork, ArtworkViewModel>()
                .ForMember(d => d.ImageFraming, o => o.MapFrom(s => s.ImageFraming == null ? null : FramingHelper.Parse(s.ImageFraming)))
                .ForMember(d => d.HasPrintFile, o => o.MapFrom(s => s.PrintFilePath != null))
                .ForMember(d => d.ImageThumbnails, o => o.Ignore());
            CreateMap<ArtworkRequest, Artwork>()
                .ForMember(d => d.Slug, o => o.Ignore())
                .ForMember(d => d.CollectionSlug, o => o.Ignore())
                .ForMember(d => d.CollectionName, o => o.Ignore())
                .ForMember(d => d.Title, o => o.MapFrom(s => s.Title!.Trim()))
                .ForMember(d => d.Description, o => o.MapFrom(s => string.IsNullOrWhiteSpace(s.Description) ? null : s.Description.Trim()))
                .ForMember(d => d.ImagePath, o => o.Ignore())
                .ForMember(d => d.ImageAlt, o => o.Ignore())
                .ForMember(d => d.ImageFraming, o => o.Ignore())
                .ForMember(d => d.ImageWidth, o => o.Ignore())
                .ForMember(d => d.ImageHeight, o => o.Ignore())
                .ForMember(d => d.PrintFilePath, o => o.Ignore())
                .ForMember(d => d.PrintWidth, o => o.Ignore())
                .ForMember(d => d.PrintHeight, o => o.Ignore())
                .ForMember(d => d.PrintBytes, o => o.Ignore())
                .ForMember(d => d.CreatedAt, o => o.Ignore())
                .ForMember(d => d.UpdatedAt, o => o.Ignore())
                .ForMember(d => d.PublishedAt, o => o.Ignore());   // posée par le dépôt à la première mise en ligne

            CreateMap<HomeImage, HomeImageViewModel>()
                .ForMember(d => d.Framing, o => o.MapFrom(s => s.Framing == null ? null : FramingHelper.Parse(s.Framing)));

            CreateMap<Customer, AccountViewModel>()
                .ForMember(d => d.Country, o => o.MapFrom(s => s.ResidenceCountry));
            CreateMap<AccountProfileRequest, Customer>(MemberList.Source)
                .ForMember(d => d.ResidenceCountry, o => o.MapFrom(s => s.Country))
                .ForMember(d => d.Country, o => o.Ignore())
                .ForSourceMember(s => s.Country, o => o.DoNotValidate());

            CreateMap<Theme, ThemeViewModel>();
            CreateMap<ThemeRequest, Theme>()
                .ForMember(d => d.Slug, o => o.Ignore())
                .ForMember(d => d.CollectionName, o => o.Ignore())
                .ForMember(d => d.CreatedAt, o => o.Ignore())
                .ForMember(d => d.UpdatedAt, o => o.Ignore());
        }
    }
}
